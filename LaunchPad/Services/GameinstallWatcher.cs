using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LaunchPad.Model;

namespace LaunchPad.Services
{
	public class GameInstallWatcher : IDisposable
	{
		private readonly GameService _gameService;
		private readonly SettingsService _settingsService;
		private readonly List<FileSystemWatcher> _watchers = new();

		private readonly Dictionary<string, FileSystemWatcher> _exeWatchersByPath =
			new(StringComparer.OrdinalIgnoreCase);

		// Gyors (platform) scannerek debounce-a
		private readonly object _debounceLock = new();
		private Timer? _debounceTimer;

		private NotifyCollectionChangedEventHandler? _collectionChangedHandler;
		private bool _disposed;

		private static readonly TimeSpan DebounceDelay = TimeSpan.FromSeconds(5);

		// -------------------------------------------------------------------
		// CUSTOM MAPPÁK: beállítások
		// -------------------------------------------------------------------

		// Ennyi időnként fut a háttérciklus (új elemek, esedékes szkennelések, mappák karbantartása).
		private static readonly TimeSpan CustomTick = TimeSpan.FromSeconds(5);

		// Ennyi ideig nem történhet semmi egy elemben (almappa / exe), mielőtt nekilátunk.
		// Kicsomagolás / másolás közben az események folyamatosan újraindítják a számlálást.
		private static readonly TimeSpan CustomQuietPeriod = TimeSpan.FromSeconds(10);

		// "Kész van-e a másolás": a mappa mérete + fájlszáma két mérés között (ennyi idővel) nem változhat.
		// Ez fogja meg azt is, ha egy nagy fájl csendben, esemény nélkül másolódik.
		private static readonly TimeSpan CustomSettleDelay = TimeSpan.FromSeconds(10);

		// Ha a szken nem talált használható exe-t, így próbáljuk újra (utána feladjuk).
		private static readonly TimeSpan[] CustomRetryDelays =
		{
			TimeSpan.FromSeconds(30),
			TimeSpan.FromSeconds(60),
			TimeSpan.FromSeconds(120),
		};

		// Biztonsági háló: ilyen időnként átnézzük, nincs-e a custom mappákban olyan elem, ami kimaradt.
		private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(5);

		private sealed class PendingScan
		{
			public PendingScan(string root, string entry, DateTime nowUtc, bool fromSweep)
			{
				Root = root;
				Entry = entry;
				LastActivityUtc = nowUtc;
				FromSweep = fromSweep;
			}

			public string Root { get; }
			public string Entry { get; }
			public DateTime LastActivityUtc { get; set; }
			public DateTime NextAttemptUtc { get; set; } = DateTime.MinValue;
			public string? LastSignature { get; set; }
			public int Attempts { get; set; }

			/// <summary>Átnézésből jött (nem friss másolás): ilyenkor nincs értelme sokszor újra próbálni.</summary>
			public bool FromSweep { get; set; }
		}

		private readonly object _customLock = new();
		private readonly Dictionary<string, FileSystemWatcher> _customWatchers = new(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<string, PendingScan> _pendingScans = new(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _gaveUp = new(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _dirtyRoots = new(StringComparer.OrdinalIgnoreCase);
		private DateTime _lastSweepUtc = DateTime.UtcNow;
		private Timer? _customTimer;
		private int _customRunning;

		public GameInstallWatcher(GameService gameService, SettingsService settingsService)
		{
			_gameService = gameService;
			_settingsService = settingsService;
		}

		/// <summary>A UI szálról hívandó (az App.OnStartup-ból).</summary>
		public void Start()
		{
			foreach (var steamLibrary in GameScanner.FindSteamLibraries())
			{
				var commonPath = Path.Combine(steamLibrary, "steamapps", "common");
				WatchForNewFolders(commonPath);
			}

			WatchForNewFiles(
				@"C:\ProgramData\Epic\EpicGamesLauncher\Data\Manifests",
				"*.item");

			WatchForNewFolders(@"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games");

			WatchForNewFolders(@"C:\Program Files\EA Games");
			WatchForNewFolders(@"C:\Program Files (x86)\Origin Games");

			WatchForNewFolders(@"C:\Program Files (x86)\GOG Galaxy\Games");

			WatchForNewFiles(
				Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
					@"Microsoft\Windows\Start Menu\Programs"),
				"*.lnk",
				includeSubdirectories: true);

			WatchForNewFiles(
				@"C:\ProgramData\Microsoft\Windows\Start Menu\Programs",
				"*.lnk",
				includeSubdirectories: true);

			foreach (var customFolder in _settingsService.Current.CustomGameFolders.ToList())
			{
				WatchCustomFolder(customFolder);
			}

			// Minden mar ismert jatek exejere kulon, azonnali torles-figyelo -
			// launchertol fuggetlenul eszreveszi, ha egy konkret exe eltunik,
			// meg akkor is, ha a korulotte levo mappa nem valtozik (pl.
			// Battle.net-es jatekok, amiket a fenti mappa-watcherek nem
			// figyelnek).
			foreach (var game in _gameService.Games.ToList())
			{
				WatchGameExecutable(game);
				game.PropertyChanged += OnGamePropertyChanged;
			}

			_collectionChangedHandler = OnGamesCollectionChanged;
			_gameService.Games.CollectionChanged += _collectionChangedHandler;

			// Induláskor minden custom mappát átnézünk: ami új vagy kimaradt (pl. az app zárva volt,
			// amikor bemásoltad), az a háttérben kerül be a könyvtárba.
			lock (_customLock)
			{
				foreach (var root in _settingsService.Current.CustomGameFolders)
					_dirtyRoots.Add(root);
			}

			_customTimer = new Timer(
				callback: async _ => await CustomTickAsync(),
				state: null,
				dueTime: CustomTick,
				period: CustomTick);
		}

		// A később hozzáadott játékok is kapjanak exe-watchert ÉS PropertyChanged feliratkozást
		// (különben egy új játéknál a "Change exe path" nem állítaná át a figyelt fájlt).
		private void OnGamesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
		{
			if (e.NewItems != null)
			{
				foreach (Game game in e.NewItems)
				{
					game.PropertyChanged += OnGamePropertyChanged;
					WatchGameExecutable(game);
				}
			}

			if (e.OldItems != null)
			{
				foreach (Game game in e.OldItems)
					game.PropertyChanged -= OnGamePropertyChanged;

				RemoveUnusedExeWatchers();
			}
		}

		private void WatchForNewFolders(string path)
		{
			if (!Directory.Exists(path)) return;

			var watcher = TryCreateWatcher(
				() => new FileSystemWatcher(path)
				{
					NotifyFilter = NotifyFilters.DirectoryName,
					IncludeSubdirectories = false,
				},
				path);

			if (watcher == null) return;

			watcher.Created += OnChangeDetected;
			watcher.Deleted += OnChangeDetected;
			Register(watcher);
		}

		private void WatchForNewFiles(string path, string filter, bool includeSubdirectories = false)
		{
			if (!Directory.Exists(path)) return;

			var watcher = TryCreateWatcher(
				() => new FileSystemWatcher(path, filter)
				{
					NotifyFilter = NotifyFilters.FileName,
					IncludeSubdirectories = includeSubdirectories,
				},
				path);

			if (watcher == null) return;

			watcher.Created += OnChangeDetected;
			watcher.Deleted += OnChangeDetected;
			Register(watcher);
		}

		// Az EnableRaisingEvents dobhat (hozzáférés megtagadva, a mappa közben eltűnt, lecsatolt
		// meghajtó) - egy ilyen figyelő hibája ne vigye el az egész indítást.
		private static FileSystemWatcher? TryCreateWatcher(Func<FileSystemWatcher> factory, string path)
		{
			FileSystemWatcher? watcher = null;
			try
			{
				watcher = factory();
				watcher.EnableRaisingEvents = true;
				return watcher;
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[GameInstallWatcher] Nem figyelhető: {path} | {ex.Message}");
				watcher?.Dispose();
				return null;
			}
		}

		private void Register(FileSystemWatcher watcher)
		{
			_watchers.Add(watcher);
		}

		// -------------------------------------------------------------------
		// GYORS SCANNEREK (Steam / Epic / Start Menu / ...)
		// -------------------------------------------------------------------

		private void OnChangeDetected(object sender, FileSystemEventArgs e)
		{
			lock (_debounceLock)
			{
				if (_disposed) return;

				_debounceTimer?.Dispose();
				_debounceTimer = new Timer(
					callback: async _ => await RunScanSafelyAsync(),
					state: null,
					dueTime: DebounceDelay,
					period: Timeout.InfiniteTimeSpan);
			}
		}

		private async Task RunScanSafelyAsync()
		{
			try
			{
				if (_disposed) return;
				await _gameService.ScanAndMergeAsync();
				_gameService.MarkMissingGamesAsDeleted();
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[GameInstallWatcher] Scan hiba: {ex.Message}");
			}
		}

		// -------------------------------------------------------------------
		// CUSTOM MAPPÁK: figyelés
		// -------------------------------------------------------------------

		/// <summary>
		/// Custom mappa figyelése (almappákkal együtt). Igaz, ha most kezdtük el figyelni.
		/// A UI szálról hívandó.
		/// </summary>
		public bool WatchCustomFolder(string path)
		{
			if (_disposed || string.IsNullOrWhiteSpace(path)) return false;
			if (_customWatchers.ContainsKey(path)) return false;
			if (!Directory.Exists(path)) return false;   // a háttérciklus később újra próbálja

			var watcher = TryCreateWatcher(
				() => new FileSystemWatcher(path)
				{
					NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName,
					IncludeSubdirectories = true,
					InternalBufferSize = 64 * 1024,
				},
				path);

			if (watcher == null) return false;

			// Törlést nem figyelünk: azt az exe-nkénti figyelő és a rendszeres ellenőrzés már kezeli.
			watcher.Created += (_, e) => OnCustomActivity(path, e.FullPath);
			watcher.Renamed += (_, e) => OnCustomActivity(path, e.FullPath);
			watcher.Error += (_, _) => OnCustomWatcherError(path);

			_customWatchers[path] = watcher;
			_watchers.Add(watcher);
			return true;
		}

		private void UnwatchCustomFolder(string root)
		{
			if (_customWatchers.Remove(root, out var watcher))
			{
				_watchers.Remove(watcher);
				try
				{
					watcher.EnableRaisingEvents = false;
					watcher.Dispose();
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"[GameInstallWatcher] Custom watcher leszedése: {ex.Message}");
				}
			}

			lock (_customLock)
			{
				var keys = _pendingScans
					.Where(kv => string.Equals(kv.Value.Root, root, StringComparison.OrdinalIgnoreCase))
					.Select(kv => kv.Key)
					.ToList();

				foreach (var key in keys)
					_pendingScans.Remove(key);

				_dirtyRoots.Remove(root);
			}
		}

		/// <summary>Háttérszálról hívódik, minden egyes létrejött / átnevezett fájlra vagy mappára.</summary>
		private void OnCustomActivity(string root, string fullPath)
		{
			if (_disposed) return;

			var entry = GetEntryPath(root, fullPath);
			if (entry == null) return;

			var now = DateTime.UtcNow;

			lock (_customLock)
			{
				_gaveUp.Remove(entry);

				// Már figyelt, épp másolódó elem: bármilyen mozgás azt jelenti, hogy még nincs vége.
				if (_pendingScans.TryGetValue(entry, out var pending))
				{
					pending.LastActivityUtc = now;
					pending.LastSignature = null;
					pending.FromSweep = false;
					return;
				}
			}

			// Új elemnél csak a mappák és az exe-k számítanak (a sok apró fájl nem ébreszt fel semmit).
			if (!IsRelevantPath(fullPath) || !IsUsableEntry(entry)) return;

			lock (_customLock)
			{
				if (_disposed) return;
				_pendingScans.TryAdd(entry, new PendingScan(root, entry, now, fromSweep: false));
			}
		}

		private void OnCustomWatcherError(string root)
		{
			// Puffer-túlcsordulás: események vesztek el, ezért az egész gyökérmappát újra át kell nézni.
			lock (_customLock)
			{
				if (_disposed) return;
				_dirtyRoots.Add(root);
			}
		}

		/// <summary>A gyökérmappa alatti első szintű elem útvonala (az almappa, vagy a közvetlenül benne lévő exe).</summary>
		private static string? GetEntryPath(string root, string fullPath)
		{
			try
			{
				var relative = Path.GetRelativePath(root, fullPath);

				if (relative == "." || relative == ".." ||
					relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
					Path.IsPathRooted(relative))
					return null;

				var first = relative.Split(
					new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, 2)[0];

				return string.IsNullOrEmpty(first) ? null : Path.Combine(root, first);
			}
			catch
			{
				return null;
			}
		}

		private static bool IsRelevantPath(string fullPath)
		{
			try
			{
				return fullPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || Directory.Exists(fullPath);
			}
			catch
			{
				return false;
			}
		}

		/// <summary>Rejtett / rendszer elemet (pl. $RECYCLE.BIN) és a nem exe fájlokat nem szkennelünk.</summary>
		private static bool IsUsableEntry(string entry)
		{
			try
			{
				var attributes = File.GetAttributes(entry);
				if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return false;

				return (attributes & FileAttributes.Directory) != 0
					|| entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
			}
			catch
			{
				return false;
			}
		}

		// -------------------------------------------------------------------
		// CUSTOM MAPPÁK: háttérciklus
		// -------------------------------------------------------------------

		private async Task CustomTickAsync()
		{
			if (_disposed) return;
			if (Interlocked.CompareExchange(ref _customRunning, 1, 0) != 0) return;

			try
			{
				await ReconcileCustomFoldersAsync();
				await SweepAsync();
				await ProcessPendingAsync();
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[GameInstallWatcher] Custom ciklus hiba: {ex.Message}");
			}
			finally
			{
				Volatile.Write(ref _customRunning, 0);
			}
		}

		/// <summary>
		/// Karbantartás: a Settingsben később felvett mappák figyelése elindul, a törölteké leáll,
		/// és az indításkor még nem elérhető mappa (pl. külső lemez) is megkapja a figyelőjét, amint megjelenik.
		/// </summary>
		private async Task ReconcileCustomFoldersAsync()
		{
			var dispatcher = System.Windows.Application.Current?.Dispatcher;
			if (dispatcher == null) return;

			await dispatcher.InvokeAsync(() =>
			{
				if (_disposed) return;

				var wanted = new HashSet<string>(
					_settingsService.Current.CustomGameFolders.Where(f => !string.IsNullOrWhiteSpace(f)),
					StringComparer.OrdinalIgnoreCase);

				foreach (var root in wanted)
				{
					if (!_customWatchers.ContainsKey(root) && WatchCustomFolder(root))
					{
						// Most jelent meg a mappa: ami közben bekerült, azt nem láttuk.
						lock (_customLock) _dirtyRoots.Add(root);
					}
				}

				foreach (var root in _customWatchers.Keys.Where(k => !wanted.Contains(k)).ToList())
					UnwatchCustomFolder(root);
			});
		}

		/// <summary>
		/// Átnézi a custom mappákat olyan elemekért, amikhez még nincs játék a könyvtárban.
		/// Indításkor, puffer-túlcsordulás után és 5 percenként fut.
		/// </summary>
		private async Task SweepAsync()
		{
			List<string> dirty;
			bool periodic;

			lock (_customLock)
			{
				dirty = _dirtyRoots.ToList();
				_dirtyRoots.Clear();

				periodic = DateTime.UtcNow - _lastSweepUtc >= SweepInterval;
				if (periodic) _lastSweepUtc = DateTime.UtcNow;
			}

			if (dirty.Count == 0 && !periodic) return;

			var dispatcher = System.Windows.Application.Current?.Dispatcher;
			if (dispatcher == null) return;

			var found = await dispatcher.InvokeAsync(() =>
			{
				var roots = periodic
					? dirty.Union(_customWatchers.Keys, StringComparer.OrdinalIgnoreCase).ToList()
					: dirty;

				return _gameService.FindUnknownCustomEntries(roots);
			});

			var now = DateTime.UtcNow;

			lock (_customLock)
			{
				foreach (var entry in found)
				{
					if (_pendingScans.ContainsKey(entry.FullPath)) continue;

					// Ami már egyszer nem adott játékot, azt nem nézzük újra (csak ha történik benne valami).
					if (dirty.Count == 0 && _gaveUp.Contains(entry.FullPath)) continue;

					_pendingScans[entry.FullPath] = new PendingScan(entry.Root, entry.FullPath, now, fromSweep: true);
				}
			}
		}

		private async Task ProcessPendingAsync()
		{
			var now = DateTime.UtcNow;
			List<PendingScan> due;

			lock (_customLock)
			{
				due = _pendingScans.Values
					.Where(p => now - p.LastActivityUtc >= CustomQuietPeriod && now >= p.NextAttemptUtc)
					.ToList();
			}

			foreach (var item in due)
			{
				if (_disposed) return;
				await ProcessOneAsync(item);
			}
		}

		private async Task ProcessOneAsync(PendingScan item)
		{
			var started = DateTime.UtcNow;

			// 1) Megvan még?
			if (!File.Exists(item.Entry) && !Directory.Exists(item.Entry))
			{
				lock (_customLock) _pendingScans.Remove(item.Entry);
				return;
			}

			// 2) Befejeződött a másolás? A méret + fájlszám két egymás utáni méréskor azonos kell legyen.
			string signature = await Task.Run(() => ComputeSignature(item.Entry));

			bool stable;
			lock (_customLock)
			{
				stable = item.LastSignature != null && item.LastSignature == signature;
				if (!stable)
				{
					item.LastSignature = signature;
					item.NextAttemptUtc = DateTime.UtcNow + CustomSettleDelay;
				}
			}

			if (!stable) return;

			// 3) Szken (csak ez az egy elem)
			int found;
			try
			{
				found = await _gameService.ScanEntriesAndMergeAsync(
					new[] { new CustomEntry(item.Root, item.Entry) });
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[GameInstallWatcher] Custom szken hiba ({item.Entry}): {ex.Message}");
				found = 0;
			}

			lock (_customLock)
			{
				if (!_pendingScans.ContainsKey(item.Entry)) return;   // közben leszedték

				if (found > 0)
				{
					if (item.LastActivityUtc <= started)
					{
						_pendingScans.Remove(item.Entry);
					}
					else
					{
						// A szken alatt még történt valami: kicsit később újra ránézünk.
						item.LastSignature = null;
						item.Attempts = 0;
					}
					return;
				}

				// Még nincs használható exe (pl. még csak félig van kicsomagolva): újrapróbálás.
				item.Attempts++;
				int maxRetries = item.FromSweep ? 0 : CustomRetryDelays.Length;

				if (item.Attempts > maxRetries)
				{
					_pendingScans.Remove(item.Entry);
					_gaveUp.Add(item.Entry);
					return;
				}

				item.LastSignature = null;
				item.NextAttemptUtc = DateTime.UtcNow + CustomRetryDelays[item.Attempts - 1];
			}
		}

		/// <summary>Fájlszám + összméret. Ha két mérés között változik, még folyik a másolás / kicsomagolás.</summary>
		private static string ComputeSignature(string entry)
		{
			try
			{
				if (File.Exists(entry))
					return "f:" + new FileInfo(entry).Length;

				long bytes = 0;
				int count = 0;

				var options = new EnumerationOptions
				{
					RecurseSubdirectories = true,
					IgnoreInaccessible = true,
					AttributesToSkip = 0,
				};

				foreach (var file in new DirectoryInfo(entry).EnumerateFiles("*", options))
				{
					bytes += file.Length;
					count++;
				}

				return $"d:{count}:{bytes}";
			}
			catch
			{
				return "error";
			}
		}

		// -------------------------------------------------------------------
		// PER-EXE TORLES FIGYELES
		// -------------------------------------------------------------------

		private void OnGamePropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			// Ha a jatek Source-a megvaltozik (pl. "Change exe path"), az uj
			// path-ra is fel kell venni egy watchert, a regit pedig le kell szedni.
			if (e.PropertyName != nameof(Game.Source)) return;
			if (sender is Game game)
			{
				WatchGameExecutable(game);
				RemoveUnusedExeWatchers();
			}
		}

		private void WatchGameExecutable(Game game)
		{
			// A watcher a MOST figyelt útvonalat jegyzi meg (nem a game.Source-ot olvassa az eseménykor):
			// ha közben a Source megváltozott, a régi fájl törlése nem jelölheti töröltnek az új exe-t.
			var watchedPath = game.Source;

			if (string.IsNullOrWhiteSpace(watchedPath)) return;
			if (_exeWatchersByPath.ContainsKey(watchedPath)) return; // ezt a fajlt mar figyeljuk

			var folder = Path.GetDirectoryName(watchedPath);
			var fileName = Path.GetFileName(watchedPath);
			if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(fileName) || !Directory.Exists(folder)) return;

			var watcher = TryCreateWatcher(
				() => new FileSystemWatcher(folder, fileName)
				{
					NotifyFilter = NotifyFilters.FileName,
					IncludeSubdirectories = false,
				},
				watchedPath);

			if (watcher == null) return;

			// Az eseménykor mindig a fájl TÉNYLEGES állapotát nézzük (egy átnevezés, ami
			// ide érkezik, pl. "game.exe.tmp" -> "game.exe", nem törlés).
			watcher.Deleted += (_, _) => SyncDeletedStateOnUi(watchedPath);
			watcher.Renamed += (_, _) => SyncDeletedStateOnUi(watchedPath);
			watcher.Created += (_, _) => SyncDeletedStateOnUi(watchedPath);

			_exeWatchersByPath[watchedPath] = watcher;
			_watchers.Add(watcher);
		}

		// Azokat a fájlfigyelőket, amelyik útvonalat már egyetlen játék sem használja
		// (pl. "Change exe path" után a régi exe, vagy összevont duplikátum), leszedjük.
		private void RemoveUnusedExeWatchers()
		{
			var inUse = new HashSet<string>(
				_gameService.Games.Select(g => g.Source).Where(s => !string.IsNullOrWhiteSpace(s)),
				StringComparer.OrdinalIgnoreCase);

			foreach (var path in _exeWatchersByPath.Keys.Where(k => !inUse.Contains(k)).ToList())
			{
				var watcher = _exeWatchersByPath[path];
				_exeWatchersByPath.Remove(path);
				_watchers.Remove(watcher);

				try
				{
					watcher.EnableRaisingEvents = false;
					watcher.Dispose();
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"[GameInstallWatcher] Watcher leszedése: {ex.Message}");
				}
			}
		}

		// A FileSystemWatcher esemenyei hatterszalon futnak, a Games gyujtemeny es a Game
		// tulajdonsagai viszont (a Library/Home nezetek miatt) csak a UI szalrol modosithatok.
		private void SyncDeletedStateOnUi(string path)
		{
			bool isDeleted;
			try { isDeleted = !File.Exists(path); }
			catch { return; }

			var dispatcher = System.Windows.Application.Current?.Dispatcher;
			if (dispatcher == null) return;

			dispatcher.BeginInvoke(new Action(() =>
			{
				if (_disposed) return;

				var game = _gameService.Games.FirstOrDefault(g =>
					string.Equals(g.Source, path, StringComparison.OrdinalIgnoreCase));

				if (game != null && game.IsDeleted != isDeleted)
					game.IsDeleted = isDeleted;
			}));
		}

		public void Dispose()
		{
			if (_disposed) return;
			_disposed = true;

			if (_collectionChangedHandler != null)
				_gameService.Games.CollectionChanged -= _collectionChangedHandler;

			foreach (var game in _gameService.Games)
				game.PropertyChanged -= OnGamePropertyChanged;

			foreach (var watcher in _watchers)
			{
				try
				{
					watcher.EnableRaisingEvents = false;
					watcher.Dispose();
				}
				catch { }
			}
			_watchers.Clear();
			_exeWatchersByPath.Clear();
			_customWatchers.Clear();

			lock (_debounceLock)
			{
				_debounceTimer?.Dispose();
				_debounceTimer = null;
			}

			_customTimer?.Dispose();
			_customTimer = null;

			lock (_customLock)
			{
				_pendingScans.Clear();
				_dirtyRoots.Clear();
				_gaveUp.Clear();
			}
		}
	}
}
