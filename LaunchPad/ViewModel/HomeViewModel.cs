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
	internal partial class HomeViewModel : ObservableObject, IDisposable
	{
		private const double ChartHeight = 110;
		private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
		private static readonly string[] LongDays = { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };

		private readonly GameService _gameService;
		private readonly GameLauncher _launcher;
		private readonly DispatcherTimer _weekTimer;
		private bool _wasRunning;
		private DateTime _day = DateTime.Today;
		private bool _disposed;

		public ObservableCollection<Game> Favourites { get; }

		/// <summary>"This week" panel: ma / utolsó 7 nap / legjobb nap.</summary>
		public ObservableCollection<StatTile> WeekTiles { get; } = new();

		/// <summary>Az utolsó 7 nap oszlopdiagramja (a mai nap kiemelve).</summary>
		public ObservableCollection<ColumnItem> Last7Days { get; } = new();

		/// <summary>A hét legtöbbet játszott játékai.</summary>
		public ObservableCollection<RankedGame> TopThisWeek { get; } = new();

		[ObservableProperty]
		private bool hasWeekActivity;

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

			// Heti statisztika: induláskor kiszámoljuk, utána csak akkor frissítjük, ha fut játék,
			// épp most állt le egy, vagy átfordult a nap (mint a Statistics oldalon).
			RefreshWeek();
			_weekTimer = new DispatcherTimer(DispatcherPriority.Background, Application.Current.Dispatcher)
			{
				Interval = TimeSpan.FromSeconds(10)
			};
			_weekTimer.Tick += OnWeekTick;
			_weekTimer.Start();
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

			_weekTimer.Stop();
			_weekTimer.Tick -= OnWeekTick;

			_gameService.Games.CollectionChanged -= OnCollectionChanged;
			foreach (var game in _gameService.Games)
				game.PropertyChanged -= OnGamePropertyChanged;
		}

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

		/// <summary>"View All": átvált a Library oldalra.</summary>
		[RelayCommand]
		private void ViewAll()
		{
			(System.Windows.Application.Current as App)?.OpenLibrary();
		}

		private void OnGamePropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName != nameof(Game.IsFavourite)
			 && e.PropertyName != nameof(Game.IsDeleted)
			 && e.PropertyName != nameof(Game.IsExcluded)) return;
			if (sender is not Game game) return;

			bool shown = IsShownAsFavourite(game);
			if (shown && !Favourites.Contains(game)) Favourites.Add(game);
			else if (!shown && Favourites.Contains(game)) Favourites.Remove(game);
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
		}

		// -------------------------------------------------------------------
		// HETI STATISZTIKA
		// -------------------------------------------------------------------

		private void OnWeekTick(object? sender, EventArgs e)
		{
			bool running = _gameService.Games.Any(g => g.IsRunning);
			if (running || _wasRunning || DateTime.Today != _day)
				RefreshWeek();
			_wasRunning = running;
		}

		private void RefreshWeek()
		{
			var today = DateTime.Today;
			_day = today;

			var weekStart = today.AddDays(-6);
			var nowLocal = DateTime.Now;

			var daily = new double[7];                              // 0 = 6 napja, 6 = ma
			var perGame = new Dictionary<Game, double>();
			var perGameSessions = new Dictionary<Game, int>();
			var gamesToday = new HashSet<Game>();

			foreach (var game in _gameService.Games.Where(g => !g.IsExcluded))
			{
				foreach (var session in game.Sessions)
				{
					var start = session.StartedAt.ToLocalTime();
					var end = session.EndedAt.ToLocalTime();
					if (end > nowLocal) end = nowLocal;
					if (end <= weekStart) continue;
					if (start < weekStart) start = weekStart;

					perGameSessions[game] = perGameSessions.GetValueOrDefault(game) + 1;

					// Az éjfélen átnyúló session mindkét napra helyesen számít.
					var cursor = start;
					while (cursor < end)
					{
						var next = cursor.Date.AddDays(1);
						if (next > end) next = end;

						double seconds = (next - cursor).TotalSeconds;
						int index = (cursor.Date - weekStart).Days;
						if (index >= 0 && index < 7)
						{
							daily[index] += seconds;
							if (index == 6) gamesToday.Add(game);
						}

						perGame[game] = perGame.GetValueOrDefault(game) + seconds;
						cursor = next;
					}
				}
			}

			double total = daily.Sum();
			HasWeekActivity = total >= 1;

			// --- Csempék
			double best = daily.Max();
			string bestValue = best >= 1 ? Dur(best) : "—";
			string bestCaption = best >= 1
				? LongDays[(int)weekStart.AddDays(Array.IndexOf(daily, best)).DayOfWeek]
				: "No play yet";

			Fill(WeekTiles, new List<StatTile>
			{
				new("TODAY", Dur(daily[6]),
					gamesToday.Count == 0 ? "Nothing played yet" : Plural(gamesToday.Count, "game") + " played"),
				new("LAST 7 DAYS", Dur(total),
					total >= 1 ? $"avg {Dur(total / 7)} / day" : "Nothing played"),
				new("BEST DAY", bestValue, bestCaption),
			});

			// --- Oszlopdiagram
			Fill(Last7Days, Enumerable.Range(0, 7).Select(i =>
			{
				var day = weekStart.AddDays(i);
				double seconds = daily[i];
				bool has = seconds >= 1;
				double height = has && best > 0 ? Math.Max(4, seconds / best * ChartHeight) : 3;

				return new ColumnItem(
					day == today ? "Today" : day.ToString("ddd", Inv),
					has ? Dur(seconds) : string.Empty,
					height,
					has,
					day == today);
			}).ToList());

			// --- Legtöbbet játszott a héten
			var ranked = perGame
				.Where(kv => kv.Value >= 1)
				.OrderByDescending(kv => kv.Value)
				.ThenBy(kv => kv.Key.Name, StringComparer.CurrentCultureIgnoreCase)
				.Take(5)
				.ToList();
			double top = ranked.Count > 0 ? ranked[0].Value : 1;

			Fill(TopThisWeek, ranked.Select((kv, i) => new RankedGame(
				i + 1,
				kv.Key.Name,
				kv.Key.Icon,
				Dur(kv.Value),
				Plural(perGameSessions.GetValueOrDefault(kv.Key), "session") + " this week",
				kv.Value / top)).ToList());
		}

		private static string Dur(double seconds) => Game.FormatDuration((int)Math.Round(seconds));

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
