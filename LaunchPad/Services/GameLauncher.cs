using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LaunchPad.Helpers;
using LaunchPad.Model;
using LaunchPad.View;

namespace LaunchPad.Services
{
	public enum LaunchOutcome
	{
		Started,
		AlreadyRunning,
		FileMissing,
		Cancelled,   // pl. a felhasználó nemet mondott az UAC kérdésre, vagy a popupban (első indítás / gaming modes) a Cancel-re nyomott
		Failed
	}

	public sealed record LaunchResult(LaunchOutcome Outcome, string? Message = null);

	/// <summary>
	/// Elindítja a játékot. A session nyitását/zárását NEM ez végzi, hanem a GameProcessMonitor,
	/// ezért az app-on kívülről (Steam, Explorer, parancsikon) indított játék is ugyanúgy követve lesz.
	///
	/// Indítás előtt:
	///  - ha a játékot még sosem indítottuk az appból, felugrik az exe megerősítő ablak (OK vagy Change exe path),
	///  - "Ask" módban felugrik a gaming modes ablak (amíg nem OK-zzuk, a játék nem indul),
	///  - ha kell, elindítja a Steamet és megvárja, amíg kész,
	///  - elindítja a kiválasztott appokat (Spotify, YouTube, Discord, egyéni exe-k).
	/// Indítás után a Settings szerint az ablak a tálcára kerülhet, és a játék bezárásakor visszanyílhat.
	/// A UI szálról használandó.
	/// </summary>
	public class GameLauncher
	{
		// Dupla kattintás ellen: a monitor csak pár másodperc múlva látja meg a processzt.
		private static readonly TimeSpan LaunchCooldown = TimeSpan.FromSeconds(8);

		// "Hide, then reopen" módban: ennyi ideig várjuk, hogy a játék processze egyáltalán megjelenjen.
		// Ha addig nem indul el (pl. azonnal összeomlott), az ablak akkor is visszajön, nehogy elveszzen a tálcán.
		private static readonly TimeSpan RestoreStartTimeout = TimeSpan.FromSeconds(90);

		private readonly GameProcessMonitor _monitor;
		private readonly GameModeService _modes;
		private readonly SettingsService _settings;
		private readonly GameService _games;
		private readonly Dictionary<Game, DateTime> _recentLaunches = new();

		// Azok a játékok, amiknél épp folyik az indítás (popup / Steam-várakozás közben).
		private readonly HashSet<Game> _pending = new();

		/// <summary>Egy játék, aminek a bezárására az elrejtett ablak visszanyitásához várunk.</summary>
		private sealed class RestoreWatch
		{
			public bool SawRunning;
			public DispatcherTimer? StartTimeout;
			public PropertyChangedEventHandler? Handler;
		}

		private readonly Dictionary<Game, RestoreWatch> _restoreWatches = new();

		public GameLauncher(GameProcessMonitor monitor, GameModeService modes, SettingsService settings, GameService games)
		{
			_monitor = monitor;
			_modes = modes;
			_settings = settings;
			_games = games;
		}

		private static Window? VisibleMainWindow() =>
			Application.Current.MainWindow is { IsVisible: true } main ? main : null;

		public async Task<LaunchResult> LaunchAsync(Game game)
		{
			if (game.IsRunning || _pending.Contains(game))
				return new LaunchResult(LaunchOutcome.AlreadyRunning);

			if (_recentLaunches.TryGetValue(game, out var launchedAt) &&
				DateTime.UtcNow - launchedAt < LaunchCooldown)
				return new LaunchResult(LaunchOutcome.AlreadyRunning);

			var exe = PathHelper.NormalizeFile(game.Source);
			if (exe == null || !File.Exists(exe))
			{
				game.IsDeleted = true;
				return new LaunchResult(LaunchOutcome.FileMissing,
					$"A játék fájlja nem található:\n{game.Source}");
			}

			_pending.Add(game);
			try
			{
				// ---- Első indítás az appból: az exe megerősítése (vagy cseréje).
				if (!game.ExeConfirmed)
				{
					var confirm = new ConfirmExeWindow(game, VisibleMainWindow());

					if (confirm.ShowDialog() != true)
						return new LaunchResult(LaunchOutcome.Cancelled);

					if (confirm.NewExePath != null)
					{
						// Ugyanaz, mint a Library "Change exe path..." menüpontja.
						_games.ChangeGameExecutable(game, confirm.NewExePath);

						exe = PathHelper.NormalizeFile(game.Source);
						if (exe == null || !File.Exists(exe))
						{
							game.IsDeleted = true;
							return new LaunchResult(LaunchOutcome.FileMissing,
								$"A játék fájlja nem található:\n{game.Source}");
						}

						game.IsDeleted = false;
					}

					game.ExeConfirmed = true;
				}

				var behavior = _modes.GetEffectiveBehavior(game);
				List<string> toolIds = new();
				bool startSteam = game.ShouldStartSteam;

				if (behavior == LaunchBehavior.Ask)
				{
					// A játék addig NEM indul, amíg a popupot nem okéztuk.
					var window = new GameModeWindow(game, GameModeWindowMode.Launch, _modes, VisibleMainWindow());

					if (window.ShowDialog() != true)
						return new LaunchResult(LaunchOutcome.Cancelled);

					toolIds = window.SelectedToolIds;
					startSteam = window.StartSteam;

					if (window.RememberChoice)
						_modes.ApplyChoice(game, toolIds, startSteam);
				}
				else if (behavior == LaunchBehavior.Auto)
				{
					toolIds = (game.GameModeIds ?? new List<string>()).ToList();
				}

				// A Steam-játékok csak akkor indulnak rendesen, ha a Steam már fut.
				if (startSteam)
					await _modes.EnsureSteamRunningAsync();

				// Az appok a játék ELŐTT indulnak, hogy a játék ablaka kerüljön legfelülre.
				if (toolIds.Count > 0)
					_modes.StartTools(toolIds);

				try
				{
					var startInfo = new ProcessStartInfo
					{
						FileName = exe,
						// Sok játék a saját mappájából keresi az erőforrásait.
						WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty,
						// ShellExecute: az admin jogot kérő (manifest) játékoknál is megjelenik az UAC kérdés.
						UseShellExecute = true
					};

					using var process = Process.Start(startInfo);
				}
				catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
				{
					// ERROR_CANCELLED: az UAC-t elutasították, ez nem hiba.
					return new LaunchResult(LaunchOutcome.Cancelled);
				}
				catch (Exception ex)
				{
					return new LaunchResult(LaunchOutcome.Failed,
						$"A játék nem indítható:\n{ex.Message}");
				}

				_recentLaunches[game] = DateTime.UtcNow;
				_monitor.RequestFastPoll();

				return new LaunchResult(LaunchOutcome.Started);
			}
			finally
			{
				_pending.Remove(game);
			}
		}

		/// <summary>Mint a LaunchAsync, de hiba esetén üzenetet is mutat, siker esetén pedig az ablakot a Settings szerint kezeli.</summary>
		public async Task<LaunchResult> LaunchWithFeedbackAsync(Game game)
		{
			var result = await LaunchAsync(game);

			// Sikeres indítás után a LaunchPad ablaka (a Settings szerint) a tálcára kerül, és esetleg visszanyílik.
			// A játékidő-követés a tálcán is fut tovább.
			if (result.Outcome == LaunchOutcome.Started)
				ApplyWindowBehavior(game);

			if (result.Outcome is LaunchOutcome.FileMissing or LaunchOutcome.Failed)
			{
				MessageBox.Show(
					result.Message ?? "Ismeretlen hiba.",
					"LaunchPad",
					MessageBoxButton.OK,
					MessageBoxImage.Warning);
			}

			return result;
		}

		// -------------------------------------------------------------------
		// ABLAK ELREJTÉSE / VISSZANYITÁSA
		// -------------------------------------------------------------------

		private void ApplyWindowBehavior(Game game)
		{
			var behavior = _settings.Current.PlayWindowBehavior;
			if (behavior == GamePlayWindowBehavior.KeepOpen) return;

			// Ha az ablak úgysem látszott, nincs mit elrejteni (és később visszanyitni sem).
			if (VisibleMainWindow() == null) return;

			(Application.Current as App)?.HideMainWindowToTray();

			if (behavior == GamePlayWindowBehavior.HideAndRestore)
				WatchForRestore(game);
		}

		/// <summary>
		/// Figyeli a játékot: amint elindult majd leállt (vagy sosem indult el), és nincs több figyelt játék,
		/// az ablak visszajön. A Game.IsRunning-et a GameProcessMonitor állítja, a UI szálon.
		/// </summary>
		private void WatchForRestore(Game game)
		{
			if (_restoreWatches.ContainsKey(game)) return;

			var watch = new RestoreWatch { SawRunning = game.IsRunning };

			watch.Handler = (_, e) =>
			{
				if (e.PropertyName != nameof(Game.IsRunning)) return;

				if (game.IsRunning)
				{
					// A játék megjelent: innentől csak a leállására várunk.
					watch.SawRunning = true;
					watch.StartTimeout?.Stop();
					return;
				}

				if (watch.SawRunning)
					EndWatch(game);
			};
			game.PropertyChanged += watch.Handler;

			if (!watch.SawRunning)
			{
				watch.StartTimeout = new DispatcherTimer(DispatcherPriority.Background, Application.Current.Dispatcher)
				{
					Interval = RestoreStartTimeout
				};
				watch.StartTimeout.Tick += (_, _) =>
				{
					if (!watch.SawRunning) EndWatch(game);
				};
				watch.StartTimeout.Start();
			}

			_restoreWatches[game] = watch;
		}

		private void EndWatch(Game game)
		{
			if (!_restoreWatches.Remove(game, out var watch)) return;

			if (watch.Handler != null) game.PropertyChanged -= watch.Handler;
			watch.StartTimeout?.Stop();

			RestoreWindowIfIdle();
		}

		/// <summary>Visszahozza az ablakot, ha már egyetlen figyelt játék sem fut, és az ablak épp el van rejtve.</summary>
		private void RestoreWindowIfIdle()
		{
			if (_restoreWatches.Count > 0 || App.IsExiting) return;
			if (Application.Current is not App app) return;

			// Ha közben kézzel megnyitottad az ablakot, nem rántjuk vissza elé a fókuszt.
			if (Application.Current.MainWindow is { } window &&
				(!window.IsVisible || window.WindowState == WindowState.Minimized))
			{
				app.ShowMainWindow();
			}
		}

		/// <summary>
		/// Szépen bezárja a játékot (mintha az ablak X gombjára kattintottunk volna - NEM a feladat befejezése).
		/// Visszaadja, hány processz kapott bezárási kérést; 0, ha egyik sem reagált (pl. nincs ablaka).
		/// </summary>
		public int CloseGame(Game game) => _monitor.RequestClose(game);
	}
}
