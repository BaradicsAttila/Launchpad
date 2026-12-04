using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using LaunchPad.Model;
using LaunchPad.Services;

namespace LaunchPad.ViewModel
{
	// A rekordok érték-egyenlőséget adnak: ha a számolt lista ugyanaz, mint a mostani,
	// a Fill() nem építi újra a gyűjteményt (nincs villogás az időzítős frissítésnél).
	public sealed record StatTile(string Label, string Value, string Caption);
	public sealed record BarItem(string Label, string ValueText, double Fraction);
	public sealed record ColumnItem(string Label, string ValueText, double BarHeight, bool HasValue, bool IsHighlighted);
	public sealed record RankedGame(int Rank, string Name, ImageSource? Icon, string ValueText, string Caption, double Fraction);
	public sealed record HighlightItem(string Label, string Value);
	public sealed record RecentSession(string Name, ImageSource? Icon, string When, string Duration, bool IsLive);

	/// <summary>
	/// A Statistics oldal adatai. Minden szám a Game tulajdonságaiból (TotalPlaytimeSeconds, LaunchCount,
	/// AverageSessionSeconds, Last24h/Week/Month/Year..., Platform, Sessions) számolódik.
	/// Nem IDisposable (a DI különben örökre megtartaná a transient példányokat) - a nézet
	/// Loaded/Unloaded eseménye hívja a Start()/Stop()-ot.
	/// </summary>
	public partial class StatisticsViewModel : ObservableObject
	{
		private const double ChartHeight = 110;
		private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

		private static readonly string[] ShortDays = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
		private static readonly string[] LongDays = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };

		private static readonly (string Name, int From, int To)[] DayParts =
		{
			("Night (00–06)", 0, 6),
			("Morning (06–12)", 6, 12),
			("Afternoon (12–18)", 12, 18),
			("Evening (18–24)", 18, 24),
		};

		private readonly GameService _gameService;
		private readonly DispatcherTimer _timer;
		private bool _wasRunning;
		private DateTime _day = DateTime.Today;

		public ObservableCollection<StatTile> OverviewTiles { get; } = new();
		public ObservableCollection<StatTile> PeriodTiles { get; } = new();
		public ObservableCollection<RankedGame> TopGames { get; } = new();
		public ObservableCollection<BarItem> PlatformBars { get; } = new();
		public ObservableCollection<BarItem> TimeOfDayBars { get; } = new();
		public ObservableCollection<ColumnItem> Last7Days { get; } = new();
		public ObservableCollection<ColumnItem> ByWeekday { get; } = new();
		public ObservableCollection<HighlightItem> Highlights { get; } = new();
		public ObservableCollection<RecentSession> RecentSessions { get; } = new();

		[ObservableProperty]
		private bool hasNoData;

		[ObservableProperty]
		private string subtitle = string.Empty;

		public StatisticsViewModel(GameService gameService)
		{
			_gameService = gameService;

			_timer = new DispatcherTimer(DispatcherPriority.Background, Application.Current.Dispatcher)
			{
				Interval = TimeSpan.FromSeconds(5)
			};
			_timer.Tick += OnTick;

			Refresh();
		}

		// -------------------------------------------------------------------
		// ÉLETCIKLUS
		// -------------------------------------------------------------------

		public void Start()
		{
			Refresh();
			_timer.Start();
		}

		public void Stop() => _timer.Stop();

		// Csak akkor számolunk újra, ha fut játék (élő session), épp most állt le egy, vagy átfordult a nap.
		private void OnTick(object? sender, EventArgs e)
		{
			bool running = _gameService.Games.Any(g => g.IsRunning);
			if (running || _wasRunning || DateTime.Today != _day)
				Refresh();
			_wasRunning = running;
		}

		// -------------------------------------------------------------------
		// SZÁMOLÁS
		// -------------------------------------------------------------------

		public void Refresh()
		{
			var today = DateTime.Today;
			_day = today;

			// A kizárt játékok nem látszanak sehol, a statisztikában sem szerepelnek.
			var games = _gameService.Games.Where(g => !g.IsExcluded).ToList();
			var played = games.Where(g => g.Sessions.Count > 0).ToList();
			var sessions = games.SelectMany(g => g.Sessions.Select(s => (Game: g, Session: s))).ToList();

			int totalSeconds = games.Sum(g => g.TotalPlaytimeSeconds);
			int sessionCount = sessions.Count;

			HasNoData = sessionCount == 0;
			Subtitle = sessionCount == 0
				? "Nothing tracked yet"
				: $"{Plural(sessionCount, "session")} across {Plural(played.Count, "game")}";

			// --- A sessionök szétosztása órákra / hétköznapokra / napokra (helyi idő szerint).
			//     Így az éjfélen átnyúló session mindkét napra helyesen számít.
			var hourSeconds = new double[24];
			var weekdaySeconds = new double[7];            // hétfő = 0
			var dailySeconds = new Dictionary<DateTime, double>();
			var nowLocal = DateTime.Now;

			foreach (var (_, s) in sessions)
			{
				var cursor = s.StartedAt.ToLocalTime();
				var end = s.EndedAt.ToLocalTime();
				if (end > nowLocal) end = nowLocal;

				while (cursor < end)
				{
					var next = new DateTime(cursor.Year, cursor.Month, cursor.Day, cursor.Hour, 0, 0, cursor.Kind).AddHours(1);
					if (next > end) next = end;

					double seconds = (next - cursor).TotalSeconds;
					hourSeconds[cursor.Hour] += seconds;
					weekdaySeconds[((int)cursor.DayOfWeek + 6) % 7] += seconds;

					var day = cursor.Date;
					dailySeconds[day] = dailySeconds.GetValueOrDefault(day) + seconds;

					cursor = next;
				}
			}

			// --- Áttekintő csempék
			string longestValue = "—", longestCaption = "No sessions yet";
			if (sessionCount > 0)
			{
				var longest = sessions.MaxBy(x => x.Session.DurationSeconds);
				longestValue = Game.FormatDuration(longest.Session.DurationSeconds);
				longestCaption = $"{longest.Game.Name} · {longest.Session.StartedAt.ToLocalTime().ToString("MMM d, yyyy", Inv)}";
			}

			Fill(OverviewTiles, new List<StatTile>
			{
				new("TOTAL PLAYTIME",
					Game.FormatDuration(totalSeconds),
					$"{played.Count} of {games.Count} games played"),
				new("SESSIONS",
					sessionCount.ToString(Inv),
					played.Count > 0 ? $"{((double)sessionCount / played.Count).ToString("0.#", Inv)} per game" : "—"),
				new("AVERAGE SESSION",
					sessionCount > 0 ? Game.FormatDuration(totalSeconds / sessionCount) : "—",
					"per launch"),
				new("LONGEST SESSION", longestValue, longestCaption),
			});

			// --- Időszakok (a Game.Last24h / LastWeek / LastMonth / LastYear tulajdonságok összege)
			int d1 = games.Sum(g => g.Last24hPlaytimeSeconds);
			int d7 = games.Sum(g => g.LastWeekPlaytimeSeconds);
			int d30 = games.Sum(g => g.LastMonthPlaytimeSeconds);
			int d365 = games.Sum(g => g.LastYearPlaytimeSeconds);
			int gamesToday = games.Count(g => g.Last24hPlaytimeSeconds > 0);

			Fill(PeriodTiles, new List<StatTile>
			{
				new("LAST 24 HOURS", Game.FormatDuration(d1),
					gamesToday == 0 ? "Nothing played" : $"{Plural(gamesToday, "game")} played"),
				new("LAST 7 DAYS", Game.FormatDuration(d7),
					d7 > 0 ? $"avg {Game.FormatDuration(d7 / 7)} / day" : "Nothing played"),
				new("LAST 30 DAYS", Game.FormatDuration(d30),
					d30 > 0 ? $"avg {Game.FormatDuration(d30 / 30)} / day" : "Nothing played"),
				new("LAST YEAR", Game.FormatDuration(d365),
					d365 > 0 ? $"avg {Game.FormatDuration(d365 / 12)} / month" : "Nothing played"),
			});

			// --- Legtöbbet játszott játékok
			var ranked = played
				.Where(g => g.TotalPlaytimeSeconds > 0)
				.OrderByDescending(g => g.TotalPlaytimeSeconds)
				.ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
				.Take(6)
				.ToList();
			int topSeconds = ranked.Count > 0 ? ranked[0].TotalPlaytimeSeconds : 1;

			Fill(TopGames, ranked.Select((g, i) => new RankedGame(
				i + 1,
				g.Name,
				g.Icon,
				Game.FormatDuration(g.TotalPlaytimeSeconds),
				$"{Plural(g.LaunchCount, "session")} · avg {Game.FormatDuration(g.AverageSessionSeconds)}",
				(double)g.TotalPlaytimeSeconds / topSeconds)).ToList());

			// --- Platformok
			var platforms = games
				.GroupBy(g => g.Platform)
				.Select(gr => (Name: gr.Key, Seconds: (double)gr.Sum(g => g.TotalPlaytimeSeconds)))
				.Where(x => x.Seconds > 0)
				.OrderByDescending(x => x.Seconds)
				.ToList();
			double platformMax = platforms.Count > 0 ? platforms[0].Seconds : 1;

			Fill(PlatformBars, platforms
				.Select(p => new BarItem(p.Name, $"{Dur(p.Seconds)} · {Percent(p.Seconds, totalSeconds)}", p.Seconds / platformMax))
				.ToList());

			// --- Napszakok
			var parts = DayParts
				.Select(p => (p.Name, Seconds: Enumerable.Range(p.From, p.To - p.From).Sum(h => hourSeconds[h])))
				.ToList();
			double partsTotal = parts.Sum(p => p.Seconds);
			double partsMax = parts.Max(p => p.Seconds);

			Fill(TimeOfDayBars, parts
				.Select(p => new BarItem(
					p.Name,
					p.Seconds >= 1 ? $"{Dur(p.Seconds)} · {Percent(p.Seconds, partsTotal)}" : "—",
					partsMax > 0 ? p.Seconds / partsMax : 0))
				.ToList());

			// --- Oszlopdiagramok
			Fill(Last7Days, MakeColumns(Enumerable.Range(0, 7)
				.Select(i => today.AddDays(i - 6))
				.Select(d => (d == today ? "Today" : d.ToString("ddd", Inv), dailySeconds.GetValueOrDefault(d), d == today))
				.ToList()));

			double weekdayMax = weekdaySeconds.Max();
			Fill(ByWeekday, MakeColumns(Enumerable.Range(0, 7)
				.Select(i => (ShortDays[i], weekdaySeconds[i], weekdayMax > 0 && weekdaySeconds[i] == weekdayMax))
				.ToList()));

			// --- Kiemelések
			string topGame = ranked.Count > 0 ? ranked[0].Name : "—";
			string topPlatform = platforms.Count > 0 ? platforms[0].Name : "—";
			string favDay = weekdayMax >= 1 ? LongDays[Array.IndexOf(weekdaySeconds, weekdayMax)] : "—";
			string favPart = partsMax >= 1 ? parts.MaxBy(p => p.Seconds).Name : "—";

			string busiest = "—";
			if (dailySeconds.Count > 0)
			{
				var best = dailySeconds.MaxBy(kv => kv.Value);
				busiest = $"{best.Key.ToString("MMM d, yyyy", Inv)} · {Dur(best.Value)}";
			}

			var (currentStreak, bestStreak) = CalculateStreaks(dailySeconds, today);

			Fill(Highlights, new List<HighlightItem>
			{
				new("Most played game", topGame),
				new("Top platform", topPlatform),
				new("Favourite day", favDay),
				new("Favourite time", favPart),
				new("Busiest day", busiest),
				new("Current streak", currentStreak > 0 ? Plural(currentStreak, "day") : "—"),
				new("Best streak", bestStreak > 0 ? Plural(bestStreak, "day") : "—"),
				new("Favourites", Plural(games.Count(g => g.IsFavourite), "game")),
				new("Never played", Plural(games.Count - played.Count, "game")),
			});

			// --- Legutóbbi sessionök
			Fill(RecentSessions, sessions
				.OrderByDescending(x => x.Session.EndedAt)
				.Take(8)
				.Select(x => new RecentSession(
					x.Game.Name,
					x.Game.Icon,
					x.Session.IsOpen && x.Game.IsRunning ? "Playing now" : DescribeWhen(x.Session.StartedAt.ToLocalTime(), today),
					Game.FormatDuration(x.Session.DurationSeconds),
					x.Session.IsOpen && x.Game.IsRunning))
				.ToList());
		}

		// -------------------------------------------------------------------
		// SEGÉDEK
		// -------------------------------------------------------------------

		private static List<ColumnItem> MakeColumns(IReadOnlyList<(string Label, double Seconds, bool Highlight)> data)
		{
			double max = data.Max(d => d.Seconds);

			return data.Select(d =>
			{
				bool has = d.Seconds >= 1;
				double height = has && max > 0 ? Math.Max(4, d.Seconds / max * ChartHeight) : 3;
				return new ColumnItem(d.Label, has ? Dur(d.Seconds) : string.Empty, height, has, d.Highlight);
			}).ToList();
		}

		private static (int Current, int Best) CalculateStreaks(Dictionary<DateTime, double> dailySeconds, DateTime today)
		{
			var days = dailySeconds
				.Where(kv => kv.Value >= 1)
				.Select(kv => kv.Key.Date)
				.OrderBy(d => d)
				.ToList();

			int best = 0, run = 0;
			DateTime? previous = null;
			foreach (var day in days)
			{
				run = previous.HasValue && (day - previous.Value).Days == 1 ? run + 1 : 1;
				best = Math.Max(best, run);
				previous = day;
			}

			// Az aktuális sorozat akkor él, ha ma vagy tegnap játszottál.
			var set = new HashSet<DateTime>(days);
			var cursor = set.Contains(today) ? today : today.AddDays(-1);
			int current = 0;
			while (set.Contains(cursor))
			{
				current++;
				cursor = cursor.AddDays(-1);
			}

			return (current, best);
		}

		private static string DescribeWhen(DateTime startLocal, DateTime today)
		{
			string day = startLocal.Date == today ? "Today"
				: startLocal.Date == today.AddDays(-1) ? "Yesterday"
				: startLocal.ToString("MMM d", Inv);

			return $"{day}, {startLocal.ToString("HH:mm", Inv)}";
		}

		private static string Dur(double seconds) => Game.FormatDuration((int)Math.Round(seconds));

		private static string Percent(double part, double total) =>
			total > 0 ? $"{(part / total * 100).ToString("0", Inv)}%" : "0%";

		private static string Plural(int count, string word) =>
			$"{count} {word}{(count == 1 ? string.Empty : "s")}";

		private static void Fill<T>(ObservableCollection<T> target, IReadOnlyList<T> items)
		{
			if (target.SequenceEqual(items)) return;

			target.Clear();
			foreach (var item in items)
				target.Add(item);
		}
	}
}
