using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaunchPad.Model;
using LaunchPad.Services;

namespace LaunchPad.ViewModel
{
	/// <summary>
	/// A LeftMenu alján levő "Now Playing" panel adatai:
	///  - RecentGames: a legutóbb játszott játékok, legfelül a most futó / legutóbbi;
	///  - HasRunningGame: igaz, ha épp fut valamelyik játék (zöld kör "Now Playing"),
	///    különben hamis (piros kör "Not playing").
	///
	/// Singleton: a LeftMenu az alkalmazás teljes élete alatt él, ezért nincs Dispose.
	/// A lista nem épül újra minden változásnál: a játékok a helyükre mozognak, így nincs villogás.
	/// </summary>
	public partial class NowPlayingViewModel : ObservableObject
	{
		// Ennyi játék látszik a listában (a többi a görgetéssel sem jelenik meg).
		private const int MaxItems = 8;

		// A "2 hours ago" jellegű feliratok ennyiként frissülnek.
		private static readonly TimeSpan LabelRefreshInterval = TimeSpan.FromSeconds(30);

		private readonly GameService _gameService;
		private readonly GameLauncher _launcher;
		private readonly Dispatcher _dispatcher;
		private readonly DispatcherTimer _labelTimer;
		private bool _syncQueued;

		public ObservableCollection<Game> RecentGames { get; } = new();

		/// <summary>Igaz, ha épp fut játék (a fejléc kör színe és szövege ettől függ).</summary>
		[ObservableProperty]
		private bool hasRunningGame;

		/// <summary>Hamis, ha még egyetlen játékot sem játszottunk (ilyenkor üres-állapot szöveg látszik).</summary>
		public bool HasRecentGames => RecentGames.Count > 0;

		public NowPlayingViewModel(GameService gameService, GameLauncher launcher)
		{
			_gameService = gameService;
			_launcher = launcher;
			_dispatcher = Application.Current.Dispatcher;

			foreach (var game in _gameService.Games)
				game.PropertyChanged += OnGamePropertyChanged;

			_gameService.Games.CollectionChanged += OnGamesCollectionChanged;
			RecentGames.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRecentGames));

			SyncRecent();

			_labelTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
			{
				Interval = LabelRefreshInterval
			};
			_labelTimer.Tick += (_, _) =>
			{
				// A futó játék felirata ("Playing for") magától frissül a monitor miatt,
				// a többié (pl. "Last played: 5 minutes ago") csak így.
				foreach (var game in RecentGames.ToList())
					if (!game.IsRunning) game.RefreshRelativeTimes();
			};
			_labelTimer.Start();
		}

		// -------------------------------------------------------------------
		// PARANCS
		// -------------------------------------------------------------------

		/// <summary>Játék indítása a listából. A session nyitását a GameProcessMonitor végzi.</summary>
		[RelayCommand]
		private void Launch(Game? game)
		{
			if (game == null) return;
			_launcher.LaunchWithFeedback(game);
		}

		// -------------------------------------------------------------------
		// ESEMÉNYEK
		// -------------------------------------------------------------------

		private void OnGamesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
		{
			if (e.NewItems != null)
				foreach (Game game in e.NewItems)
					game.PropertyChanged += OnGamePropertyChanged;

			if (e.OldItems != null)
				foreach (Game game in e.OldItems)
					game.PropertyChanged -= OnGamePropertyChanged;

			QueueSync();
		}

		private void OnGamePropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			// Csak azok a változások számítanak, amik a lista tartalmát / sorrendjét érintik.
			if (e.PropertyName != nameof(Game.IsRunning)
			 && e.PropertyName != nameof(Game.LastPlayedUtc)
			 && e.PropertyName != nameof(Game.IsDeleted)
			 && e.PropertyName != nameof(Game.IsExcluded)) return;

			QueueSync();
		}

		/// <summary>
		/// Egy játék futás közben másodpercenként több PropertyChanged-et is küld (a monitor
		/// "még fut" jelzése) - ezeket egyetlen szinkronizálássá vonjuk össze.
		/// </summary>
		private void QueueSync()
		{
			if (_syncQueued) return;
			_syncQueued = true;

			_dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
			{
				_syncQueued = false;
				SyncRecent();
			}));
		}

		// -------------------------------------------------------------------
		// LISTA SZINKRONIZÁLÁSA
		// -------------------------------------------------------------------

		private static bool IsListed(Game game) =>
			!game.IsExcluded && !game.IsDeleted && game.LastPlayedUtc.HasValue;

		/// <summary>
		/// Kiszámolja, mi kerüljön a listába (a futók legelöl, utána az utoljára játszottak),
		/// majd a meglévő gyűjteményt ehhez igazítja Move/Insert/Remove hívásokkal.
		/// </summary>
		private void SyncRecent()
		{
			var desired = _gameService.Games
				.Where(IsListed)
				.OrderByDescending(g => g.IsRunning)
				.ThenByDescending(g => g.LastPlayedUtc)
				.ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
				.Take(MaxItems)
				.ToList();

			for (int i = 0; i < desired.Count; i++)
			{
				var game = desired[i];

				if (i < RecentGames.Count && ReferenceEquals(RecentGames[i], game))
					continue;

				int existing = RecentGames.IndexOf(game);
				if (existing >= 0) RecentGames.Move(existing, i);
				else RecentGames.Insert(i, game);
			}

			while (RecentGames.Count > desired.Count)
				RecentGames.RemoveAt(RecentGames.Count - 1);

			HasRunningGame = desired.Any(g => g.IsRunning);
		}
	}
}
