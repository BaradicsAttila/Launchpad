using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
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
		Cancelled,   // pl. a felhasználó nemet mondott az UAC kérdésre, vagy a "gaming modes" popupban a Cancel-re nyomott
		Failed
	}

	public sealed record LaunchResult(LaunchOutcome Outcome, string? Message = null);

	/// <summary>
	/// Elindítja a játékot. A session nyitását/zárását NEM ez végzi, hanem a GameProcessMonitor,
	/// ezért az app-on kívülről (Steam, Explorer, parancsikon) indított játék is ugyanúgy követve lesz.
	///
	/// Indítás előtt:
	///  - "Ask" módban felugrik a gaming modes ablak (amíg nem OK-zzuk, a játék nem indul),
	///  - ha kell, elindítja a Steamet és megvárja, amíg kész,
	///  - elindítja a kiválasztott appokat (Spotify, YouTube, Discord, egyéni exe-k).
	/// A UI szálról használandó.
	/// </summary>
	public class GameLauncher
	{
		// Dupla kattintás ellen: a monitor csak pár másodperc múlva látja meg a processzt.
		private static readonly TimeSpan LaunchCooldown = TimeSpan.FromSeconds(8);

		private readonly GameProcessMonitor _monitor;
		private readonly GameModeService _modes;
		private readonly SettingsService _settings;
		private readonly Dictionary<Game, DateTime> _recentLaunches = new();

		// Azok a játékok, amiknél épp folyik az indítás (popup / Steam-várakozás közben).
		private readonly HashSet<Game> _pending = new();

		public GameLauncher(GameProcessMonitor monitor, GameModeService modes, SettingsService settings)
		{
			_monitor = monitor;
			_modes = modes;
			_settings = settings;
		}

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
				var behavior = _modes.GetEffectiveBehavior(game);
				List<string> toolIds = new();
				bool startSteam = game.ShouldStartSteam;

				if (behavior == LaunchBehavior.Ask)
				{
					// A játék addig NEM indul, amíg a popupot nem okéztuk.
					var owner = Application.Current.MainWindow is { IsVisible: true } main ? main : null;
					var window = new GameModeWindow(game, GameModeWindowMode.Launch, _modes, owner);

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

		/// <summary>Mint a LaunchAsync, de hiba esetén üzenetet is mutat.</summary>
		public async Task<LaunchResult> LaunchWithFeedbackAsync(Game game)
		{
			var result = await LaunchAsync(game);

			// Sikeres indítás után a LaunchPad a tálcára kerül (ha ez be van kapcsolva a Settingsben).
			// A játékidő-követés a tálcán is fut tovább.
			if (result.Outcome == LaunchOutcome.Started && _settings.Current.HideToTrayOnPlay)
				(Application.Current as App)?.HideMainWindowToTray();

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

		/// <summary>
		/// Szépen bezárja a játékot (mintha az ablak X gombjára kattintottunk volna - NEM a feladat befejezése).
		/// Visszaadja, hány processz kapott bezárási kérést; 0, ha egyik sem reagált (pl. nincs ablaka).
		/// </summary>
		public int CloseGame(Game game) => _monitor.RequestClose(game);
	}
}
