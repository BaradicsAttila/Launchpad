using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaunchPad.Model;
using LaunchPad.Services;

namespace LaunchPad.ViewModel
{
	/// <summary>A "Recently added" lista egy sora: a játék + a felirata ("2 days ago · Steam").</summary>
	public sealed record RecentlyAddedItem(Game Game, string Caption);

	internal partial class HomeViewModel : ObservableObject, IDisposable
	{
		private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
		private static readonly int[] MilestoneHours = { 1000, 500, 250, 100, 50, 25, 10 };

		private readonly GameService _gameService;
		private readonly GameLauncher _launcher;
		private readonly DispatcherTimer _timer;
		private readonly List<(string Label, string Text)> _insights = new();
		private int _insightIndex;
		private bool _wasRunning;
		private bool _refreshQueued;
		private DateTime _day = DateTime.Today;
		private bool _disposed;

		public ObservableCollection<Game> Favourites { get; }

		/// <summary>A legutóbb hozzáadott játékok (max. 4) - innen egy kattintással kedvenc lehet.</summary>
		public ObservableCollection<RecentlyAddedItem> RecentlyAdded { get; } = new();

		/// <summary>Az alsó csempesor: összes játékidő, hét, streak, legtöbbet játszott, könyvtár.</summary>
		public ObservableCollection<StatTile> StatTiles { get; } = new();

		// -------------------------------------------------------------------
		// HERO: amíg fut egy játék, a Favourites helyén ez látszik
		// -------------------------------------------------------------------

		[ObservableProperty]
		[NotifyPropertyChangedFor(nameof(HasHero))]
		private Game? heroGame;

		public bool HasHero => HeroGame != null;

		[ObservableProperty] private string heroSession = "—";
		[ObservableProperty] private string heroTotal = "—";
		[ObservableProperty] private string heroWeek = "—";
		[ObservableProperty] private string heroSessions = "—";
		[ObservableProperty] private string heroMoreText = string.Empty;

		// -------------------------------------------------------------------
		// SÁV + PICKER KÁRTYA
		// -------------------------------------------------------------------

		[ObservableProperty] private string insightLabel = "TIP";
		[ObservableProperty] private string insightText = "Play a game and your highlights will show up here.";

		/// <summary>A "What should I play?" kártya alsó sora.</summary>
		[ObservableProperty] private string pickCardHint = string.Empty;

		public int TotalGamesCount => _gameService.TotalGamesCount;

		public HomeViewModel(GameService gameService, GameLauncher launcher)
		{
			_gameService = gameService;
			_launcher = launcher;
			Favourites = new ObservableCollection<Game>(_gameService.Games.Where(IsShownAsFavourite));

			foreach (var game in _gameService.Games)
			{
				game.PropertyChanged += OnGamePropertyChanged;
			}

			_gameService.Games.CollectionChanged += OnCollectionChanged;

			UpdateHero();
			RefreshRecent();
			RefreshStats();

			// 10 mp-enként: a sáv szövege vált, és ha fut játék / épp leállt egy / átfordult a nap, a számok frissülnek.
			_timer = new DispatcherTimer(DispatcherPriority.Background, Application.Current.Dispatcher)
			{
				Interval = TimeSpan.FromSeconds(10)
			};
			_timer.Tick += OnTick;
			_timer.Start();
		}

		/// <summary>
		/// A kizárt ("Excluded") játék nem jelenik meg sehol, a törölt (hiányzó exe) játékot pedig
		/// nem lehet elindítani - egyik sem való a kedvencek közé a főoldalon.
		/// </summary>
		private static bool IsShownAsFavourite(Game game) =>
			game.IsFavourite && !game.IsExcluded && !game.IsDeleted;

		/// <summary>
		/// A nézet minden megnyitáskor új VM-et kap; a Dispose nélkül a régi VM-ek örökre
		/// életben maradnának és minden játékváltozásra dolgoznának (memóriaszivárgás).
		/// </summary>
		public void Dispose()
		{
			if (_disposed) return;
			_disposed = true;

			_timer.Stop();
			_timer.Tick -= OnTick;

			_gameService.Games.CollectionChanged -= OnCollectionChanged;
			foreach (var game in _gameService.Games)
				game.PropertyChanged -= OnGamePropertyChanged;
		}

		// -------------------------------------------------------------------
		// PARANCSOK
		// -------------------------------------------------------------------

		[RelayCommand]
		private async Task Play(Game? game)
		{
			if (game == null) return;
			await _launcher.LaunchWithFeedbackAsync(game);
		}

		/// <summary>A kártya csillagára kattintva a játék kikerül a kedvencek közül (a lista magától frissül).</summary>
		[RelayCommand]
		private void RemoveFavourite(Game? game)
		{
			if (game == null) return;
			game.IsFavourite = false;
		}

		/// <summary>A "Recently added" sor csillaga: kedvenc be / ki.</summary>
		[RelayCommand]
		private void ToggleFavourite(Game? game)
		{
			if (game == null) return;
			game.IsFavourite = !game.IsFavourite;
		}

		/// <summary>"View All": átvált a Library oldalra.</summary>
		[RelayCommand]
		private void ViewAll()
		{
			(Application.Current as App)?.OpenLibrary();
		}

		/// <summary>A "What should I play?" kártya: megnyitja a Pick oldalt.</summary>
		[RelayCommand]
		private void OpenPicker()
		{
			(Application.Current as App)?.OpenPicker();
		}

		/// <summary>Szépen bezárja a futó játékot (mint az X gomb, nem a feladat befejezése).</summary>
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

		// -------------------------------------------------------------------
		// ESEMÉNYEK
		// -------------------------------------------------------------------

		private void OnGamePropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (sender is not Game game) return;

			switch (e.PropertyName)
			{
				case nameof(Game.IsRunning):
					UpdateHero();
					break;

				// Futás közben a monitor másodpercenként jelzi, hogy "még fut" - ilyenkor csak a hero szövegei frissülnek.
				case nameof(Game.RecentStatusLabel):
					if (ReferenceEquals(game, HeroGame)) UpdateHeroTexts();
					break;

				case nameof(Game.IsFavourite):
				case nameof(Game.IsDeleted):
				case nameof(Game.IsExcluded):
					bool shown = IsShownAsFavourite(game);
					if (shown && !Favourites.Contains(game)) Favourites.Add(game);
					else if (!shown && Favourites.Contains(game)) Favourites.Remove(game);

					if (e.PropertyName != nameof(Game.IsFavourite)) QueueRefresh();
					break;
			}
		}

		private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
		{
			if (e.NewItems != null)
			{
				foreach (Game game in e.NewItems)
				{
					game.PropertyChanged += OnGamePropertyChanged;
					if (IsShownAsFavourite(game)) Favourites.Add(game);
				}
			}
			if (e.OldItems != null)
				foreach (Game game in e.OldItems)
				{
					game.PropertyChanged -= OnGamePropertyChanged;
					Favourites.Remove(game);
				}

			QueueRefresh();
		}

		/// <summary>Egy scan alatt sok játék érkezik egyszerre: ezeket egyetlen újraszámolássá vonjuk össze.</summary>
		private void QueueRefresh()
		{
			if (_refreshQueued || _disposed) return;
			_refreshQueued = true;

			Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
			{
				_refreshQueued = false;
				if (_disposed) return;

				UpdateHero();
				RefreshRecent();
				RefreshStats();
			}));
		}

		private void OnTick(object? sender, EventArgs e)
		{
			bool running = _gameService.Games.Any(g => g.IsRunning);
			if (running || _wasRunning || DateTime.Today != _day)
				RefreshStats();
			_wasRunning = running;

			RefreshRecent();   // a "2 hours ago" feliratok frissítése
			RotateInsight();
		}

		// -------------------------------------------------------------------
		// HERO
		// -------------------------------------------------------------------

		private void UpdateHero()
		{
			var running = _gameService.Games
				.Where(g => g.IsRunning && !g.IsExcluded)
				.OrderByDescending(g => g.ActiveSession?.StartedAt ?? DateTime.MinValue)
				.ToList();

			var hero = running.FirstOrDefault();
			HeroMoreText = running.Count > 1 ? $"+{running.Count - 1} more running" : string.Empty;

			if (!ReferenceEquals(hero, HeroGame))
				HeroGame = hero;

			UpdateHeroTexts();
		}

		private void UpdateHeroTexts()
		{
			var game = HeroGame;
			if (game == null) return;

			var session = game.ActiveSession;
			HeroSession = session == null ? "—"
				: session.DurationSeconds < 1 ? "Just started"
				: Game.FormatDuration(session.DurationSeconds);

			HeroTotal = game.TotalPlaytimeFormatted;
			HeroWeek = Game.FormatDuration(game.LastWeekPlaytimeSeconds);
			HeroSessions = game.LaunchCount.ToString(Inv);
		}

		// -------------------------------------------------------------------
		// RECENTLY ADDED
		// -------------------------------------------------------------------

		private void RefreshRecent()
		{
			var now = DateTime.UtcNow;

			var items = _gameService.Games
				.Where(g => !g.IsExcluded && !g.IsDeleted && g.AddedAtUtc.HasValue)
				.OrderByDescending(g => g.AddedAtUtc)
				.Take(4)
				.Select(g => new RecentlyAddedItem(g, $"Added {Ago(now - g.AddedAtUtc!.Value)}  ·  {g.Platform}"))
				.ToList();

			Fill(RecentlyAdded, items);
		}

		private static string Ago(TimeSpan span)
		{
			if (span.TotalMinutes < 1) return "just now";
			if (span.TotalHours < 1) return Plural((int)span.TotalMinutes, "minute") + " ago";
			if (span.TotalDays < 1) return Plural((int)span.TotalHours, "hour") + " ago";
			if (span.TotalDays < 30) return Plural((int)span.TotalDays, "day") + " ago";
			if (span.TotalDays < 365) return Plural((int)(span.TotalDays / 30), "month") + " ago";
			return Plural((int)(span.TotalDays / 365), "year") + " ago";
		}

		// -------------------------------------------------------------------
		// STATISZTIKA + SÁV
		// -------------------------------------------------------------------

		private void RefreshStats()
		{
			var today = DateTime.Today;
			_day = today;

			var games = _gameService.Games.Where(g => !g.IsExcluded).ToList();
			var sessions = games.SelectMany(g => g.Sessions.Select(s => (Game: g, Session: s))).ToList();

			int totalSeconds = games.Sum(g => g.TotalPlaytimeSeconds);
			int playedCount = games.Count(g => g.TotalPlaytimeSeconds > 0);
			int neverPlayed = games.Count(g => g.TotalPlaytimeSeconds == 0 && !g.IsDeleted);

			// A "LIBRARY" csempe csak a ténylegesen meglévő játékokat számolja (a törölteket / kizártakat nem).
			int installedCount = games.Count(g => !g.IsDeleted);
			int weekSeconds = games.Sum(g => g.LastWeekPlaytimeSeconds);

			// --- streak: egymást követő napok, amikor volt játék
			var days = new HashSet<DateTime>();
			foreach (var (_, s) in sessions)
			{
				days.Add(s.StartedAt.ToLocalTime().Date);
				days.Add(s.EndedAt.ToLocalTime().Date);
			}

			int bestStreak = 0, run = 0;
			DateTime? previous = null;
			foreach (var day in days.OrderBy(d => d))
			{
				run = previous.HasValue && (day - previous.Value).Days == 1 ? run + 1 : 1;
				bestStreak = Math.Max(bestStreak, run);
				previous = day;
			}

			int streak = 0;
			var cursor = days.Contains(today) ? today : today.AddDays(-1);
			while (days.Contains(cursor))
			{
				streak++;
				cursor = cursor.AddDays(-1);
			}

			var topGames = games
				.Where(g => g.TotalPlaytimeSeconds > 0)
				.OrderByDescending(g => g.TotalPlaytimeSeconds)
				.ToList();
			var top = topGames.FirstOrDefault();

			Fill(StatTiles, new List<StatTile>
			{
				new("TOTAL PLAYTIME", Game.FormatDuration(totalSeconds),
					playedCount == 0 ? "Nothing played yet" : $"across {Plural(playedCount, "game")}"),
				new("LAST 7 DAYS", Game.FormatDuration(weekSeconds),
					weekSeconds > 0 ? $"avg {Game.FormatDuration(weekSeconds / 7)} / day" : "Nothing played"),
				new("CURRENT STREAK", streak > 0 ? Plural(streak, "day") : "—",
					bestStreak > 0 ? $"best: {Plural(bestStreak, "day")}" : "Play today to start one"),
				new("MOST PLAYED", top?.Name ?? "—",
					top != null ? Game.FormatDuration(top.TotalPlaytimeSeconds) + " in total" : "No playtime yet"),
				new("LIBRARY", Plural(installedCount, "game"),
					neverPlayed == 0 ? "You've tried them all" : $"{neverPlayed} never played"),
			});

			PickCardHint = neverPlayed > 0
				? $"{Plural(neverPlayed, "game")} still waiting for their first session."
				: "Spin a wheel, swipe through your games or roll the dice.";

			BuildInsights(games, sessions, topGames, streak, neverPlayed);
		}

		private void BuildInsights(
			List<Game> games,
			List<(Game Game, Session Session)> sessions,
			List<Game> topGames,
			int streak,
			int neverPlayed)
		{
			var list = new List<(string Label, string Text)>();

			if (streak >= 2)
				list.Add(("STREAK", $"You've played {streak} days in a row. Keep it going!"));

			int last24 = games.Sum(g => g.Last24hPlaytimeSeconds);
			if (last24 >= 60)
				list.Add(("TODAY", $"{Game.FormatDuration(last24)} of gaming in the last 24 hours."));

			// Mérföldkő: a top 3 játék legmagasabb elért óra-határa.
			foreach (var game in topGames.Take(3))
			{
				int hours = game.TotalPlaytimeSeconds / 3600;
				int mark = MilestoneHours.FirstOrDefault(m => hours >= m);
				if (mark > 0)
					list.Add(("MILESTONE", $"{mark}+ hours in {game.Name}."));
			}

			if (sessions.Count > 0)
			{
				var longest = sessions.MaxBy(x => x.Session.DurationSeconds);
				if (longest.Session.DurationSeconds >= 3600)
					list.Add(("RECORD", $"Your longest session: {Game.FormatDuration(longest.Session.DurationSeconds)} in {longest.Game.Name}."));
			}

			int fresh = games.Count(g => g.AddedAtUtc.HasValue && DateTime.UtcNow - g.AddedAtUtc.Value < TimeSpan.FromDays(7));
			if (fresh > 0)
				list.Add(("NEW", $"{Plural(fresh, "new game")} added in the last 7 days."));

			if (neverPlayed >= 3)
				list.Add(("TIP", $"{neverPlayed} games in your library are untouched. Not sure what to play? Try the picker."));

			if (list.Count == 0)
				list.Add(("TIP", "Play a game and your highlights will show up here."));

			if (_insights.SequenceEqual(list)) return;

			_insights.Clear();
			_insights.AddRange(list);
			_insightIndex = Math.Min(_insightIndex, _insights.Count - 1);
			ShowInsight();
		}

		private void RotateInsight()
		{
			if (_insights.Count <= 1) return;

			_insightIndex = (_insightIndex + 1) % _insights.Count;
			ShowInsight();
		}

		private void ShowInsight()
		{
			if (_insights.Count == 0) return;

			var (label, text) = _insights[_insightIndex];
			InsightLabel = label;
			InsightText = text;
		}

		// -------------------------------------------------------------------
		// SEGÉDEK
		// -------------------------------------------------------------------

		private static string Plural(int count, string word) =>
			$"{count} {word}{(count == 1 ? string.Empty : "s")}";

		// Ha a számolt lista ugyanaz, mint a mostani, nem építjük újra (nincs villogás az időzítős frissítésnél).
		private static void Fill<T>(ObservableCollection<T> target, IReadOnlyList<T> items)
		{
			if (target.SequenceEqual(items)) return;

			target.Clear();
			foreach (var item in items)
				target.Add(item);
		}
	}
}
