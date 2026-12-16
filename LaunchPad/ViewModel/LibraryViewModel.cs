using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaunchPad.Helpers;
using LaunchPad.Model;
using LaunchPad.Services;
using LaunchPad.View;

namespace LaunchPad.ViewModel
{
	public partial class LibraryViewModel : ObservableObject, IDisposable
	{
		private const string EveryGameName = "Every game";
		private const string FavouritesName = "Favourites";
		private const string DeletedName = "Deleted";
		private const string ExcludedName = "Excluded";

		// A rendezés ComboBox elemeinek sorrendje (Library.xaml).
		private const int SortAlphabetical = 0;
		private const int SortPlaytime = 1;
		private const int SortRecent = 2;

		private readonly GameService _gameService;
		private readonly GameLauncher _launcher;
		private readonly GameModeService _modes;

		private bool _disposed;
		private bool _suspendSort;

		/// <summary>
		/// A játékok nézete: a GameService.Games gyűjtemény fölé húzott szűrt + rendezett réteg.
		/// Élő (live shaping) nézet: ha egy játék kedvenc / törölt / kizárt lesz, vagy átnevezik,
		/// magától a helyére kerül vagy eltűnik - nem kell kézzel újraépíteni a listát.
		/// </summary>
		public ListCollectionView Games { get; }

		// SHOW csoport: Every game / Favourites / Deleted / Excluded
		public FilterGroup ShowFilter { get; }

		// SOURCE csoport: Steam / Epic / ...
		public FilterGroup SourceFilter { get; }

		[ObservableProperty]
		[NotifyPropertyChangedFor(nameof(HasSearchText))]
		private string searchText = string.Empty;

		[ObservableProperty]
		[NotifyPropertyChangedFor(nameof(SortDirectionTooltip))]
		private int selectedSortIndex;

		[ObservableProperty]
		[NotifyPropertyChangedFor(nameof(SortDirectionTooltip))]
		private bool sortDescending;

		public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

		/// <summary>
		/// A ténylegesen meglévő játékok száma (a törölt és a kizárt nem számít), a szűrőtől és a keresőtől függetlenül.
		/// Ez látszik a Library fejlécében, és ugyanezt mutatja a Home "LIBRARY" csempéje is.
		/// </summary>
		public int InstalledGamesCount => _gameService.Games.Count(g => !g.IsDeleted && !g.IsExcluded);

		public string SortDirectionTooltip => SelectedSortIndex switch
		{
			SortPlaytime => SortDescending ? "Most played first (click to reverse)" : "Least played first (click to reverse)",
			SortRecent => SortDescending ? "Newest first (click to reverse)" : "Oldest first (click to reverse)",
			_ => SortDescending ? "Z → A (click to reverse)" : "A → Z (click to reverse)",
		};

		public LibraryViewModel(GameService gameService, GameLauncher launcher, GameModeService modes)
		{
			_gameService = gameService;
			_launcher = launcher;
			_modes = modes;

			// Alapból csak az "Every game" chip van kijelölve
			ShowFilter = new FilterGroup(
				new[] { EveryGameName, FavouritesName, DeletedName, ExcludedName },
				initiallySelected: new[] { EveryGameName });

			SourceFilter = new FilterGroup(
				new[] { "Steam", "Epic", "Ubisoft", "EA", "GOG", "Battle.net", "Other" });

			// Saját (nem megosztott) nézet - így a Home vagy más nézetek nem látják a szűrőnket.
			var source = new CollectionViewSource { Source = _gameService.Games };
			Games = (ListCollectionView)source.View;
			Games.Filter = item => item is Game game && IsVisible(game);

			EnableLiveShaping();
			ApplySort();

			ShowFilter.Changed += (_, _) => Games.Refresh();
			SourceFilter.Changed += (_, _) => Games.Refresh();

			// A fejléc száma akkor frissül, ha egy játék törölt / kizárt lesz, vagy bekerül / kikerül a könyvtárból.
			foreach (var game in _gameService.Games)
				game.PropertyChanged += OnGameChanged;
			_gameService.Games.CollectionChanged += OnGamesCollectionChanged;
		}

		// -------------------------------------------------------------------
		// ÉLET­CIKLUS
		// -------------------------------------------------------------------

		/// <summary>
		/// A nézet minden megnyitáskor új VM-et kap; leállítjuk az élő szűrést/rendezést,
		/// hogy a régi VM-ek ne dolgozzanak tovább minden játékváltozásra.
		/// </summary>
		public void Dispose()
		{
			if (_disposed) return;
			_disposed = true;

			if (Games is ICollectionViewLiveShaping live)
			{
				if (live.CanChangeLiveFiltering) live.IsLiveFiltering = false;
				if (live.CanChangeLiveSorting) live.IsLiveSorting = false;
			}

			Games.Filter = null;

			_gameService.Games.CollectionChanged -= OnGamesCollectionChanged;
			foreach (var game in _gameService.Games)
				game.PropertyChanged -= OnGameChanged;
		}

		private void OnGameChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(Game.IsDeleted) || e.PropertyName == nameof(Game.IsExcluded))
				OnPropertyChanged(nameof(InstalledGamesCount));
		}

		private void OnGamesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
		{
			if (e.NewItems != null)
				foreach (Game game in e.NewItems)
					game.PropertyChanged += OnGameChanged;

			if (e.OldItems != null)
				foreach (Game game in e.OldItems)
					game.PropertyChanged -= OnGameChanged;

			OnPropertyChanged(nameof(InstalledGamesCount));
		}

		private void EnableLiveShaping()
		{
			if (Games is not ICollectionViewLiveShaping live) return;

			if (live.CanChangeLiveFiltering)
			{
				live.LiveFilteringProperties.Add(nameof(Game.IsDeleted));
				live.LiveFilteringProperties.Add(nameof(Game.IsExcluded));
				live.LiveFilteringProperties.Add(nameof(Game.IsFavourite));
				live.LiveFilteringProperties.Add(nameof(Game.Platform));
				live.LiveFilteringProperties.Add(nameof(Game.Name));
				live.IsLiveFiltering = true;
			}

			if (live.CanChangeLiveSorting)
				live.IsLiveSorting = true;
		}

		// -------------------------------------------------------------------
		// SZŰRÉS + KERESÉS
		// -------------------------------------------------------------------

		private bool IsVisible(Game game)
		{
			// 1) Állapot szerinti szűrés.
			//    Ha egy chip sincs kijelölve (All), nincs szűrés: minden látszik.
			//    Különben a kijelölt kategóriák UNIÓJA látszik.
			bool isRegular = !game.IsDeleted && !game.IsExcluded;

			bool matchesState =
				!ShowFilter.HasSelection ||
				(isRegular && ShowFilter.IsSelected(EveryGameName)) ||
				(isRegular && game.IsFavourite && ShowFilter.IsSelected(FavouritesName)) ||
				(game.IsDeleted && ShowFilter.IsSelected(DeletedName)) ||
				(game.IsExcluded && ShowFilter.IsSelected(ExcludedName));

			if (!matchesState) return false;

			// 2) Source szűrés: ha egy sincs bejelölve, nincs szűrés
			var selected = SourceFilter.SelectedNames;
			if (selected.Count > 0 && !selected.Contains(game.Platform)) return false;

			// 3) Keresés a névben (kis/nagybetű és ékezet nélkül: "witcher" megtalálja a "Witcher"-t,
			//    "arpad" az "Árpád"-ot).
			var text = SearchText.Trim();
			if (text.Length > 0)
			{
				int index = CultureInfo.CurrentCulture.CompareInfo.IndexOf(
					game.Name ?? string.Empty,
					text,
					CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

				if (index < 0) return false;
			}

			return true;
		}

		partial void OnSearchTextChanged(string value)
		{
			Games.Refresh();
		}

		[RelayCommand]
		private void ClearSearch()
		{
			SearchText = string.Empty;
		}

		// -------------------------------------------------------------------
		// RENDEZÉS
		// -------------------------------------------------------------------

		partial void OnSelectedSortIndexChanged(int value)
		{
			// Új rendezési mód: az "természetes" irány beállítása
			// (ABC: A-Z, játékidő / utoljára játszott: a legtöbb / legújabb elöl).
			_suspendSort = true;
			try { SortDescending = value != SortAlphabetical; }
			finally { _suspendSort = false; }

			ApplySort();
		}

		partial void OnSortDescendingChanged(bool value)
		{
			if (_suspendSort) return;
			ApplySort();
		}

		[RelayCommand]
		private void ToggleSortDirection()
		{
			SortDescending = !SortDescending;
		}

		private void ApplySort()
		{
			var direction = SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;

			string property = SelectedSortIndex switch
			{
				SortPlaytime => nameof(Game.TotalPlaytimeSeconds),
				SortRecent => nameof(Game.LastPlayedUtc),
				_ => nameof(Game.Name),
			};

			using (Games.DeferRefresh())
			{
				Games.SortDescriptions.Clear();
				Games.SortDescriptions.Add(new SortDescription(property, direction));

				// Egyenlőség esetén (pl. sosem játszott játékok) ABC sorrend.
				if (property != nameof(Game.Name))
					Games.SortDescriptions.Add(new SortDescription(nameof(Game.Name), ListSortDirection.Ascending));

				if (Games is ICollectionViewLiveShaping live && live.CanChangeLiveSorting)
				{
					live.LiveSortingProperties.Clear();
					live.LiveSortingProperties.Add(property);
					live.LiveSortingProperties.Add(nameof(Game.Name));
				}
			}
		}

		// -------------------------------------------------------------------
		// PARANCSOK (kártya gombjai + a 3 pontos menü)
		// -------------------------------------------------------------------

		[RelayCommand]
		private async Task LaunchGame(Game? game)
		{
			if (game == null) return;
			await _launcher.LaunchWithFeedbackAsync(game);
		}

		[RelayCommand]
		private void ToggleFavourite(Game? game)
		{
			if (game == null) return;
			game.IsFavourite = !game.IsFavourite;
		}

		/// <summary>
		/// A "Set gaming modes..." menüpont: a játék viselkedése (Default / Automatically / Ask / Don't start),
		/// a hozzá tartozó appok és a Steam-kapcsoló. Mentés után a PropertyChanged-en keresztül magától mentődik.
		/// </summary>
		[RelayCommand]
		private void EditGameModes(Game? game)
		{
			if (game == null) return;

			var owner = Application.Current.MainWindow is { IsVisible: true } main ? main : null;
			var window = new GameModeWindow(game, GameModeWindowMode.Edit, _modes, owner);

			if (window.ShowDialog() != true) return;

			game.LaunchBehaviorOverride = window.SelectedBehavior;
			_modes.ApplyChoice(game, window.SelectedToolIds, window.StartSteam);
		}

		/// <summary>
		/// "Close game": szépen bezárja a játékot (mintha az X-re kattintanánk), nem a feladat befejezése.
		/// </summary>
		[RelayCommand]
		private void CloseGame(Game? game)
		{
			if (game == null || !game.IsRunning) return;

			if (_launcher.CloseGame(game) == 0)
			{
				MessageBox.Show(
					Application.Current.MainWindow,
					"The game did not react to the close request. It may still be loading or have no window you can close - try closing it from the game itself.",
					"LaunchPad",
					MessageBoxButton.OK,
					MessageBoxImage.Information);
			}
		}

		[RelayCommand]
		private void ExcludeGame(Game? game)
		{
			if (game == null) return;
			_gameService.ExcludeGame(game);
		}

		[RelayCommand]
		private void IncludeGame(Game? game)
		{
			if (game == null) return;
			_gameService.IncludeGame(game);
		}

		[RelayCommand]
		private void ChangeExePath(Game? game)
		{
			if (game == null) return;

			// A választó a jelenlegi exe mappájában nyílik meg.
			var path = ExePicker.Pick(game, Application.Current.MainWindow);
			if (path == null) return;

			_gameService.ChangeGameExecutable(game, path);
		}

		/// <summary>
		/// Név, ikon és platform szerkesztése (ha a scanner rosszul olvasta be).
		/// A módosítás a PropertyChanged-en keresztül magától mentődik (lásd GameService.PersistedProperties).
		/// </summary>
		[RelayCommand]
		private void EditGame(Game? game)
		{
			if (game == null) return;

			var window = new EditGameWindow(game)
			{
				Owner = Application.Current.MainWindow
			};

			if (window.ShowDialog() != true) return;

			game.Name = window.GameName;
			game.PlatformOverride = window.PlatformOverride;
			game.CustomIconPath = window.CustomIconPath;
		}

		[RelayCommand]
		private void OpenLocation(Game? game)
		{
			if (game == null) return;

			var exe = PathHelper.NormalizeFile(game.Source);
			if (exe == null) return;

			try
			{
				if (File.Exists(exe))
				{
					// Megnyitja az Explorert, és kijelöli az exe-t.
					Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{exe}\"") { UseShellExecute = true });
					return;
				}

				// Az exe már nincs meg (deleted) - a mappa még meglehet.
				var folder = Path.GetDirectoryName(exe);
				if (folder != null && Directory.Exists(folder))
					Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[Library] OpenLocation hiba: {ex.Message}");
			}
		}
	}
}
