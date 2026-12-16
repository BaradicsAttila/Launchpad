using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Velopack;
using Velopack.Sources;

namespace LaunchPad.Services
{
	public enum UpdateState
	{
		/// <summary>Telepített verzió, még nem ellenőriztünk.</summary>
		Idle,
		Checking,
		UpToDate,
		Downloading,
		/// <summary>Letöltve: újraindításkor települ.</summary>
		ReadyToRestart,
		Failed,
		/// <summary>Fejlesztői build (nem Setup.exe-ből telepítve): nincs mit frissíteni.</summary>
		NotInstalled,
		/// <summary>A GitHubRepoUrl még az alapértelmezett helyőrző.</summary>
		NotConfigured
	}

	/// <summary>
	/// Önfrissítés Velopackkal, GitHub Releases-ből. Csak a Setup.exe-vel telepített verzióban működik;
	/// fejlesztés közben (Visual Studióból indítva) nem csinál semmit.
	///
	/// Menete: ellenőrzés -> letöltés a háttérben -> "ReadyToRestart". Az újraindítást a felhasználó kéri
	/// (Settings / tray menü), így egy futó játék követését sosem szakítjuk meg váratlanul. Ha nem indítja újra,
	/// a letöltött frissítés a következő indításkor települ.
	/// Minden metódus a UI szálról hívandó (az állapot UI-ra kötött).
	/// </summary>
	public sealed class UpdateService : ObservableObject
	{
		// !!! ÁLLÍTSD ÁT a saját GitHub repód címére (a kiadásokat ide töltöd fel a vpk upload-dal).
		public const string GitHubRepoUrl = "https://github.com/BaradicsAttila/Launchpad";

		private const string PlaceholderMarker = "NEVED/REPO";

		private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(20);
		private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

		private readonly SettingsService _settings;
		private readonly Dispatcher _dispatcher;
		private readonly UpdateManager? _manager;

		private UpdateInfo? _pending;
		private bool _busy;
		private bool _autoLoopStarted;

		public static bool IsConfigured =>
			!GitHubRepoUrl.Contains(PlaceholderMarker, StringComparison.OrdinalIgnoreCase);

		public UpdateState State { get; private set; }

		/// <summary>A legutóbb talált (letöltés alatt álló / kész) verzió.</summary>
		public string? LatestVersion { get; private set; }

		public int Progress { get; private set; }

		public string? Error { get; private set; }

		public UpdateService(SettingsService settings)
		{
			_settings = settings;
			_dispatcher = Application.Current.Dispatcher;

			if (IsConfigured)
			{
				try
				{
					_manager = new UpdateManager(new GithubSource(GitHubRepoUrl, null, false));
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"[UpdateService] UpdateManager létrehozása sikertelen: {ex.Message}");
				}
			}

			State = !IsConfigured ? UpdateState.NotConfigured
				: _manager?.IsInstalled == true ? UpdateState.Idle
				: UpdateState.NotInstalled;
		}

		/// <summary>A telepített verzió száma (fejlesztés közben az assembly verziója).</summary>
		public string CurrentVersionText
		{
			get
			{
				try
				{
					if (_manager?.IsInstalled == true && _manager.CurrentVersion != null)
						return _manager.CurrentVersion.ToString();
				}
				catch { }

				return Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
			}
		}

		public string StatusText => State switch
		{
			UpdateState.NotConfigured => "The update source is not set up yet.",
			UpdateState.NotInstalled => "Updates only work in the installed version (Setup.exe), not in a development build.",
			UpdateState.Checking => "Checking for updates...",
			UpdateState.UpToDate => "You are on the latest version.",
			UpdateState.Downloading => $"Downloading v{LatestVersion}... {Progress}%",
			UpdateState.ReadyToRestart => $"v{LatestVersion} is ready. Restart to finish updating, or it installs the next time you start LaunchPad.",
			UpdateState.Failed => $"Could not check for updates: {Error}",
			_ => "Press the button to look for a new version.",
		};

		// -------------------------------------------------------------------
		// ELLENŐRZÉS + LETÖLTÉS
		// -------------------------------------------------------------------

		/// <summary>Megnézi, van-e új verzió, és ha igen, le is tölti (a UI szálról hívandó).</summary>
		public async Task CheckAsync()
		{
			if (_busy || _manager == null) return;
			if (State is UpdateState.NotInstalled or UpdateState.NotConfigured or UpdateState.ReadyToRestart) return;

			_busy = true;
			try
			{
				Set(UpdateState.Checking);

				var update = await _manager.CheckForUpdatesAsync();
				if (update == null)
				{
					_pending = null;
					Set(UpdateState.UpToDate);
					return;
				}

				string version = update.TargetFullRelease.Version.ToString();
				Set(UpdateState.Downloading, version, 0);

				int lastReported = -1;
				await _manager.DownloadUpdatesAsync(update, percent =>
				{
					// Háttérszálról jön: a UI szálra tesszük, és csak akkor, ha tényleg változott a százalék.
					if (percent == lastReported) return;
					lastReported = percent;

					_dispatcher.BeginInvoke(new Action(() =>
					{
						if (State == UpdateState.Downloading)
							Set(UpdateState.Downloading, version, percent);
					}));
				});

				_pending = update;
				Set(UpdateState.ReadyToRestart, version, 100);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[UpdateService] Frissítés hiba: {ex.Message}");
				Set(UpdateState.Failed, error: ex.Message);
			}
			finally
			{
				_busy = false;
			}
		}

		/// <summary>Indításkor kis késleltetéssel, majd néhány óránként ellenőriz (ha a Settingsben be van kapcsolva).</summary>
		public void StartAutoCheck()
		{
			if (_autoLoopStarted) return;
			_autoLoopStarted = true;

			_ = AutoCheckLoopAsync();
		}

		private async Task AutoCheckLoopAsync()
		{
			try
			{
				await Task.Delay(FirstCheckDelay);

				while (!App.IsExiting)
				{
					if (_settings.Current.AutoCheckForUpdates)
						await CheckAsync();

					await Task.Delay(CheckInterval);
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[UpdateService] Automatikus ellenőrzés leállt: {ex.Message}");
			}
		}

		// -------------------------------------------------------------------
		// ALKALMAZÁS
		// -------------------------------------------------------------------

		/// <summary>
		/// Kilép az appból, a frissítő felrakja az új verziót, majd újraindítja az appot.
		/// Rendes kilépés (nem Environment.Exit): az OnExit elmenti a játékokat és a futó sessionöket.
		/// </summary>
		public void ApplyAndRestart()
		{
			if (State != UpdateState.ReadyToRestart || _manager == null || _pending == null) return;

			try
			{
				// A frissítő megvárja, amíg ez a processz kilép (silent: true, restart: true).
				_manager.WaitExitThenApplyUpdates(_pending.TargetFullRelease, true, true);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[UpdateService] Alkalmazás hiba: {ex.Message}");
				Set(UpdateState.Failed, error: ex.Message);
				return;
			}

			(Application.Current as App)?.ExitApplication();
		}

		private void Set(UpdateState state, string? version = null, int progress = 0, string? error = null)
		{
			State = state;
			LatestVersion = version ?? LatestVersion;
			Progress = progress;
			Error = error;

			OnPropertyChanged(string.Empty);
		}
	}
}
