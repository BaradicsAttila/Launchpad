
using System;
using System.Collections.Generic;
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
	/// A LeftMenu két játék-paneljének adatai:
	///  - QuickLaunchGames: a legutóbb játszott játékok (max. 6), legfelül a legutóbbi; kattintásra indíthatók;
	///  - RunningGames: CSAK a most futó játékok ("Now Playing" panel), innen nem lehet indítani.
	///    Ha egyik sem fut: HasRunningGame = false (piros kör + "Not playing").
	///
	/// Singleton: a LeftMenu az alkalmazás teljes élete alatt él, ezért nincs Dispose.
	/// A listák nem épülnek újra minden változásnál: a játékok a helyükre mozognak, így nincs villogás.
	/// </summary>
	public partial class NowPlayingViewModel : ObservableObject
	{
		// A Quick Launch ennyi játékot mutat egymás alatt.
		private const int QuickLaunchCount = 6;

		private readonly GameService _gameService;
		private readonly GameLauncher _launcher;
		private readonly Dispatcher _dispatcher;
		private bool _syncQueued;

		/// <summary>A legutóbb játszott játékok (Quick Launch).</summary>
		public ObservableCollection<Game> QuickLaunchGames { get; } = new();

		/// <summary>A most futó játékok (Now Playing).</summary>
		public ObservableCollection<Game> RunningGames { get; } = new();

		/// <summary>Igaz, ha épp fut játék (a fejléc kör színe és szövege ettől függ).</summary>
		public bool HasRunningGame => RunningGames.Count > 0;

		/// <summary>Hamis, ha még egyetlen játékot sem játszottunk (ilyenkor üres-állapot szöveg látszik).</summary>
		public bool HasQuickLaunchGames => QuickLaunchGames.Count > 0;

		public NowPlayingViewModel(GameService gameService, GameLauncher launcher)
		{
			_gameService = gameService;
			_launcher = launcher;
			_dispatcher = Application.Current.Dispatcher;

			foreach (var game in _gameService.Games)
				game.PropertyChanged += OnGamePropertyChanged;

			_gameService.Games.CollectionChanged += OnGamesCollectionChanged;
			RunningGames.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasRunningGame));
			QuickLaunchGames.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasQuickLaunchGames));

			Sync();
		}

		// -------------------------------------------------------------------
		// PARANCS
		// -------------------------------------------------------------------

		/// <summary>Játék indítása a Quick Launch listából. A session nyitását a GameProcessMonitor végzi.</summary>
		[RelayCommand]
		private async Task Launch(Game? game)
		{
			if (game == null) return;
			await _launcher.LaunchWithFeedbackAsync(game);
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
			// Csak azok a változások számítanak, amik a listák tartalmát / sorrendjét érintik.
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
				Sync();
			}));
		}

		// -------------------------------------------------------------------
		// LISTÁK SZINKRONIZÁLÁSA
		// -------------------------------------------------------------------

		private static bool IsListed(Game game) =>
			!game.IsExcluded && !game.IsDeleted && game.LastPlayedUtc.HasValue;

		private void Sync()
		{
			var listed = _gameService.Games.Where(IsListed).ToList();

			// Quick Launch: a futók legelöl, utána az utoljára játszottak (max. 6).
			var quick = listed
				.OrderByDescending(g => g.IsRunning)
				.ThenByDescending(g => g.LastPlayedUtc)
				.ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
				.Take(QuickLaunchCount)
				.ToList();

			// Now Playing: csak amelyik épp fut.
			var running = listed
				.Where(g => g.IsRunning)
				.OrderByDescending(g => g.LastPlayedUtc)
				.ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
				.ToList();

			SyncCollection(QuickLaunchGames, quick);
			SyncCollection(RunningGames, running);
		}

		/// <summary>A meglévő gyűjteményt a kívánt listához igazítja Move/Insert/Remove hívásokkal.</summary>
		private static void SyncCollection(ObservableCollection<Game> target, List<Game> desired)
		{
			for (int i = 0; i < desired.Count; i++)
			{
				var game = desired[i];

				if (i < target.Count && ReferenceEquals(target[i], game))
					continue;

				int existing = target.IndexOf(game);
				if (existing >= 0) target.Move(existing, i);
				else target.Insert(i, game);
			}

			while (target.Count > desired.Count)
				target.RemoveAt(target.Count - 1);
		}
	}
}
