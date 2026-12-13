using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using LaunchPad;
using LaunchPad.Helpers;
using LaunchPad.Model;
using LaunchPad.Services;
using LaunchPad.View;
using LaunchPad.ViewModel;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad
{
	public partial class App : Application
	{
		private ServiceProvider? _serviceProvider;
		private TrayService? _trayService;
		private MainWindow? _mainWindow;
		private bool _startupFinished;

		public static ServiceProvider ServiceProvider { get; private set; } = null!;

		/// <summary>Igaz, ha az app tényleg kilép (ilyenkor az X gomb nem rejtheti el az ablakot).</summary>
		public static bool IsExiting { get; private set; }

		// Statikus mező: a mutex élete az app élete (a GC nem szedheti össze).
		private static Mutex? _singleInstanceMutex;

		// A második példány ezen keresztül szól az elsőnek, hogy mutassa meg az ablakát
		// (tray-be rejtett appnál különben úgy tűnne, mintha az indítás nem csinált volna semmit).
		private static EventWaitHandle? _showWindowEvent;
		private const string ShowWindowEventName = @"Local\LaunchPad.ShowWindow";

		protected override async void OnStartup(StartupEventArgs e)
		{
			base.OnStartup(e);

			// Minden gomb kap egy "lenyomás" animációt (kicsit összemegy, majd visszapattan).
			PressEffect.Register();

			// Amig a vegleges MainWindow meg nem jelenik, ne alljon le az app csak
			// azert, mert kozben (pl. a progressWindow.Close() es a mainWindow.Show()
			// kozott) pillanatnyilag nincs nyitva ablak. Alapertelmezesben
			// (ShutdownMode.OnLastWindowClose) ez azonnali kilepest okozna.
			ShutdownMode = ShutdownMode.OnExplicitShutdown;

			// Egyszerre csak egy példány futhat: két példány egymás Games.json-ját
			// (és a session-adatokat) írná felül.
			_singleInstanceMutex = new Mutex(initiallyOwned: true, @"Local\LaunchPad.SingleInstance", out bool createdNew);
			if (!createdNew)
			{
				SignalRunningInstance();
				Shutdown();
				return;
			}

			StartShowWindowListener();

			DispatcherUnhandledException += OnDispatcherUnhandledException;

			bool isAutostart = e.Args.Any(a =>
				string.Equals(a, StartupHelper.AutostartArgument, StringComparison.OrdinalIgnoreCase));

			// Az async void metódusban elszálló kivétel különben "némán" megölné az appot,
			// vagy félig elindulva, láthatatlan ablakokkal, zombi processzként maradna
			// (ShutdownMode.OnExplicitShutdown miatt).
			try
			{
				await StartAsync(isAutostart);
			}
			catch (Exception ex)
			{
				LogError("Indítási hiba", ex);
				MessageBox.Show(
					$"A LaunchPad indítása sikertelen:\n{ex.Message}",
					"LaunchPad",
					MessageBoxButton.OK,
					MessageBoxImage.Error);
				IsExiting = true;
				Shutdown();
			}
		}

		private async System.Threading.Tasks.Task StartAsync(bool isAutostart)
		{
			var services = new ServiceCollection();

			services.AddSingleton<GameStorage>();
			services.AddSingleton<SettingsStorage>();

			services.AddSingleton<GameService>();
			services.AddSingleton<SettingsService>();
			services.AddSingleton<GameScanner>();
			services.AddSingleton<GameInstallWatcher>();
			services.AddSingleton<GameProcessMonitor>();
			services.AddSingleton<GameModeService>();
			services.AddSingleton<GameLauncher>();
			services.AddSingleton<NowPlayingViewModel>();
			services.AddSingleton<UpdateService>();
			services.AddSingleton<TrayService>();
			services.AddTransient<HomeViewModel>();
			services.AddTransient<LibraryViewModel>();
			services.AddTransient<SettingsViewModel>();
			services.AddTransient<StatisticsViewModel>();

			_serviceProvider = services.BuildServiceProvider();
			ServiceProvider = _serviceProvider;

			var settingsService = _serviceProvider.GetRequiredService<SettingsService>();
			var gameService = _serviceProvider.GetRequiredService<GameService>();

			// ---- Első indítás: téma, tray-viselkedés, Windows-indítás ----
			// (a régi felhasználók is egyszer megkapják, hiszen az új beállításokat ők sem láttak még)
			if (!settingsService.Current.InitialSetupCompleted)
			{
				new WelcomeSetupWindow().ShowDialog();

				settingsService.Current.InitialSetupCompleted = true;
				settingsService.Save();
			}

			// A Run bejegyzés mindig a jelenlegi exe-re mutasson (ha az app mappája változott).
			StartupHelper.Apply(settingsService.Current.StartupMode);

			// Windowsszal indult + "Start in tray": csendben, ablak nélkül.
			bool startHidden = isAutostart && settingsService.Current.StartupMode == StartupMode.Tray;

			// Gaming modes: mi történjen a Play gombnál (első indításkor, és a régi felhasználóknál is egyszer).
			// Csendes (tray) indításnál nem jön fel ablak, a kérdés a következő rendes indításkor lesz.
			if (!startHidden && !settingsService.Current.GameModeSetupCompleted)
			{
				new GameModeSetupWindow().ShowDialog();

				settingsService.Current.GameModeSetupCompleted = true;
				settingsService.Save();
			}

			// Az "első indítás" a beállításokban is nyilván van tartva: ha az első scan nem talál
			// semmit, a custom mappák ablak akkor sem jön fel minden indításkor újra.
			bool isFirstRun = !settingsService.Current.FirstRunCompleted && gameService.Games.Count == 0;
			bool quickScan = isFirstRun || settingsService.Current.ScanOnStartup;

			ScanProgressWindow? progressWindow = null;

			// Csendes (tray) indításnál nem ugrik fel haladásjelző ablak.
			ScanProgressWindow? ShowProgress()
			{
				if (startHidden) return null;
				progressWindow ??= new ScanProgressWindow();
				progressWindow.Show();
				return progressWindow;
			}

			try
			{
				if (quickScan)
				{
					// A gyors scannerek lefutnak (ha nincs kikapcsolva a Settingsben).
					await gameService.ScanAndMergeAsync(ShowProgress());
				}

				// Eltunt jatekok jelolese - olcso, csak File.Exists ellenorzes.
				gameService.MarkMissingGamesAsDeleted();

				if (isFirstRun)
				{
					progressWindow?.Hide();

					var setupWindow = new CustomFolders();
					var result = setupWindow.ShowDialog();

					settingsService.Current.FirstRunCompleted = true;
					settingsService.Save();

					if (result == true && setupWindow.WantsScan && setupWindow.SelectedFolders.Count > 0)
					{
						var folders = setupWindow.SelectedFolders.ToList();

						settingsService.Current.CustomGameFolders = folders;
						foreach (var folder in folders)
							settingsService.Current.CustomFolderLastScanUtc[folder] = DateTime.UtcNow;
						settingsService.Save();

						await gameService.DeepScanAndMergeAsync(folders, ShowProgress());
					}
				}
				// (az "else if" ág törölve: a GameInstallWatcher indításkor maga átnézi a custom mappákat,
				//  és a háttérben veszi fel az újakat)
			}
			finally
			{
				// Hiba esetén sem maradhat a haladásjelző ablak nyitva.
				progressWindow?.Close();
			}

			// A régi mentésekben maradt duplikátumok (ugyanaz az exe két néven) összevonása.
			// A monitor és a watcher indítása ELŐTT, hogy már az egyesített listát figyeljék.
			gameService.RemoveDuplicateGames();

			var installWatcher = _serviceProvider.GetRequiredService<GameInstallWatcher>();
			installWatcher.Start();

			// A session-figyelés a scan UTÁN indul: így a játékok már megkapták az InstallRoot-ot,
			// és a lemezről betöltött nyitott sessionök (összeomlás után) itt kerülnek helyreállításra.
			var processMonitor = _serviceProvider.GetRequiredService<GameProcessMonitor>();
			processMonitor.Start();

			// A tálca ikon mindig ott van, amíg az app fut.
			_trayService = _serviceProvider.GetRequiredService<TrayService>();
			_trayService.Initialize();

			_mainWindow = new MainWindow();
			Application.Current.MainWindow = _mainWindow;

			if (!startHidden)
				_mainWindow.Show();

			ShutdownMode = ShutdownMode.OnMainWindowClose;
			_startupFinished = true;

			// Frissítés-ellenőrzés a háttérben (csak a telepített verzióban csinál bármit, fejlesztés közben nem).
			_serviceProvider.GetRequiredService<UpdateService>().StartAutoCheck();

			// Csendes indításnál nem melegítünk elő: nem akarunk memóriát foglalni egy láthatatlan appnak.
			if (!startHidden)
				WarmUpLibraryView();
		}

		// -------------------------------------------------------------------
		// ABLAK / TRAY MŰVELETEK (a TrayService és a MainWindow hívja)
		// -------------------------------------------------------------------

		/// <summary>Megmutatja (és előre hozza) a főablakot, akár a tálcáról, akár minimalizált állapotból.</summary>
		public void ShowMainWindow()
		{
			if (!_startupFinished || _mainWindow == null) return;

			if (!_mainWindow.IsVisible)
				_mainWindow.Show();

			if (_mainWindow.WindowState == WindowState.Minimized)
				_mainWindow.WindowState = WindowState.Normal;

			_mainWindow.Activate();

			// A Windows néha nem enged előre ugrani a háttérből: a Topmost-trükk ezt megkerüli.
			_mainWindow.Topmost = true;
			_mainWindow.Topmost = false;
			_mainWindow.Focus();
		}

		public void OpenSettings()
		{
			ShowMainWindow();

			if (_mainWindow?.DataContext is MainPageVM vm)
				vm.IsSettingsSelected = true;
		}

		public void OpenLibrary()
		{
			ShowMainWindow();

			if (_mainWindow?.DataContext is MainPageVM vm)
				vm.IsLibrarySelected = true;
		}

		public void OpenPicker()
		{
			ShowMainWindow();

			if (_mainWindow?.DataContext is MainPageVM vm)
				vm.IsPickSelected = true;
		}

		/// <summary>Elrejti a főablakot a tálcára (pl. a Play gomb után). Az app és a játékidő-követés fut tovább.</summary>
		public void HideMainWindowToTray()
		{
			if (!_startupFinished || _mainWindow == null || !_mainWindow.IsVisible) return;

			_mainWindow.Hide();
			OnWindowHiddenToTray();
		}

		public void ExitApplication()
		{
			IsExiting = true;
			Shutdown();
		}

		/// <summary>Az ablak épp a tálcára került: az első alkalommal egy buborék elmondja, hogy az app fut tovább.</summary>
		public void OnWindowHiddenToTray()
		{
			_trayService?.ShowHiddenHintOnce();
		}

		// -------------------------------------------------------------------
		// EGYPÉLDÁNYOS FUTÁS
		// -------------------------------------------------------------------

		private static void SignalRunningInstance()
		{
			try
			{
				using var handle = EventWaitHandle.OpenExisting(ShowWindowEventName);
				handle.Set();
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[App] Az első példány nem értesíthető: {ex.Message}");
			}
		}

		private void StartShowWindowListener()
		{
			try
			{
				var handle = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
				_showWindowEvent = handle;

				var thread = new Thread(() =>
				{
					while (!IsExiting)
					{
						try { handle.WaitOne(); }
						catch { break; }

						if (IsExiting) break;
						Dispatcher.BeginInvoke(new Action(ShowMainWindow));
					}
				})
				{
					IsBackground = true,
					Name = "LaunchPad.ShowWindowListener"
				};
				thread.Start();
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[App] Show-listener hiba: {ex.Message}");
			}
		}

		// -------------------------------------------------------------------

		/// <summary>
		/// Előmelegítés: a Library nézet XAML-jének betöltési, template-felépítési és JIT költségét
		/// indításkor fizetjük meg (amíg a felhasználó a Home-ot nézi), nem az első kattintáskor.
		/// </summary>
		private void WarmUpLibraryView()
		{
			Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
			{
				try
				{
					var warm = new LaunchPad.View.Library();
					warm.Measure(new Size(1200, 800));
					warm.Arrange(new Rect(0, 0, 1200, 800));
					warm.UpdateLayout();   // ettől épülnek fel ténylegesen a template-ek

					// Soha nem került a vizuális fába, ezért az Unloaded nem fog elsülni,
					// a VM-et kézzel kell leszedni a játék-eseményekről.
					(warm.DataContext as IDisposable)?.Dispose();
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"[Warmup] {ex.Message}");
				}
			}));
		}

		private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
		{
			// Egy UI-eseménykezelő hibája ne vigye el az egész appot (és a futó session-adatokat).
			LogError("Kezeletlen UI hiba", e.Exception);
			e.Handled = true;
		}

		private static void LogError(string title, Exception ex)
		{
			Debug.WriteLine($"[App] {title}: {ex}");
			try
			{
				var folder = Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
					"LaunchPad");
				Directory.CreateDirectory(folder);
				File.AppendAllText(
					Path.Combine(folder, "error.log"),
					$"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {title}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
			}
			catch { }
		}

		/// <summary>Windows kijelentkezés / leállítás: ilyenkor az ablak nem rejtőzhet el a tálcán.</summary>
		protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
		{
			IsExiting = true;
			base.OnSessionEnding(e);
		}

		protected override void OnExit(ExitEventArgs e)
		{
			IsExiting = true;

			// Ha a második példány lépett ki, vagy az indítás hamar elhasalt, nincs mit menteni.
			if (_serviceProvider != null)
			{
				// Minden lépés külön védve van, hogy egy hiba ne akadályozza a többi mentését.

				// 1) Session-figyelés leállítása. NEM zárja le a futó játék sessionjét (a játék az app
				//    bezárása után is futhat), csak előre tolja az EndedAt-et; a nem futókat lezárja.
				try
				{
					_serviceProvider.GetRequiredService<GameProcessMonitor>().StopAndPersist();
				}
				catch (Exception ex) { Debug.WriteLine($"[OnExit] Monitor: {ex.Message}"); }

				// 2) Játékok mentése
				try
				{
					var gameService = _serviceProvider.GetRequiredService<GameService>();
					gameService.Save();
					gameService.Dispose();
				}
				catch (Exception ex) { Debug.WriteLine($"[OnExit] GameService: {ex.Message}"); }

				// 3) Beállítások mentése
				try
				{
					_serviceProvider.GetRequiredService<SettingsService>().Save();
				}
				catch (Exception ex) { Debug.WriteLine($"[OnExit] Settings: {ex.Message}"); }

				// 4) Watcherek felszabadítása
				try
				{
					_serviceProvider.GetRequiredService<GameInstallWatcher>().Dispose();
				}
				catch (Exception ex) { Debug.WriteLine($"[OnExit] Watcher: {ex.Message}"); }

				// 5) Tálca ikon eltávolítása (különben "szellem ikon" marad a tálcán)
				try { _trayService?.Dispose(); }
				catch (Exception ex) { Debug.WriteLine($"[OnExit] Tray: {ex.Message}"); }
			}

			base.OnExit(e);
		}
	}
}
