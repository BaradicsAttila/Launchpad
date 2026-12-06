using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LaunchPad.Model;
using LaunchPad.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.View
{
	/// <summary>Egy sor a session-listában.</summary>
	public sealed class SessionRow
	{
		public Session Session { get; }
		public string When { get; }
		public string Duration { get; }

		/// <summary>A most futó (nyitott) sessiont nem lehet törölni.</summary>
		public bool CanDelete { get; }

		public SessionRow(Session session)
		{
			Session = session;
			When = session.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
			Duration = session.IsOpen ? $"{Game.FormatDuration(session.DurationSeconds)} (running)" : Game.FormatDuration(session.DurationSeconds);
			CanDelete = !session.IsOpen;
		}
	}

	/// <summary>
	/// A Games.json szerkesztője. Fő használata: ha valaki utólag tölti le a LaunchPadet, de már
	/// van pl. 100 órája egy játékban, azt itt egyszerűen hozzáadhatja ("Playtime from before LaunchPad").
	/// Ez a követett sessionök MELLÉ kerül, nem hamis sessionként, így a statisztikai grafikonokat nem torzítja.
	/// </summary>
	public partial class GameDataEditorWindow : Window
	{
		private readonly GameService _gameService;
		private readonly ListCollectionView _view;
		private readonly ObservableCollection<SessionRow> _sessionRows = new();
		private readonly System.Collections.Generic.List<Session> _removed = new();

		private Game? _current;
		private bool _loading;
		private bool _dirty;
		private bool _suppressSelection;

		public GameDataEditorWindow()
		{
			InitializeComponent();

			_gameService = App.ServiceProvider.GetRequiredService<GameService>();

			// Saját nézet: a Library szűrői nem hatnak rá.
			var source = new CollectionViewSource { Source = _gameService.Games };
			_view = (ListCollectionView)source.View;
			_view.SortDescriptions.Add(new SortDescription(nameof(Game.Name), ListSortDirection.Ascending));
			_view.Filter = item => item is Game game && Matches(game);

			GameList.ItemsSource = _view;
			SessionsList.ItemsSource = _sessionRows;

			Closing += OnWindowClosing;
		}

		// -------------------------------------------------------------------
		// LISTA
		// -------------------------------------------------------------------

		private bool Matches(Game game)
		{
			var text = SearchBox?.Text.Trim() ?? string.Empty;
			if (text.Length == 0) return true;

			return CultureInfo.CurrentCulture.CompareInfo.IndexOf(
				game.Name ?? string.Empty, text,
				CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
		}

		private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => _view.Refresh();

		private void GameList_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (_suppressSelection) return;

			var next = GameList.SelectedItem as Game;
			if (ReferenceEquals(next, _current)) return;

			if (!ResolveUnsavedChanges())
			{
				// Mégse: visszaállítjuk a kijelölést.
				_suppressSelection = true;
				GameList.SelectedItem = _current;
				_suppressSelection = false;
				return;
			}

			Load(next);
		}

		/// <summary>Igaz, ha mehet tovább (nincs módosítás, vagy elmentette / elvetette).</summary>
		private bool ResolveUnsavedChanges()
		{
			if (!_dirty || _current == null) return true;

			var answer = MessageBox.Show(this,
				$"Save changes to \"{_current.Name}\"?",
				"LaunchPad",
				MessageBoxButton.YesNoCancel,
				MessageBoxImage.Question);

			return answer switch
			{
				MessageBoxResult.Yes => Commit(),
				MessageBoxResult.No => true,
				_ => false,
			};
		}

		// -------------------------------------------------------------------
		// BETÖLTÉS / MENTÉS
		// -------------------------------------------------------------------

		private void Load(Game? game)
		{
			_loading = true;
			try
			{
				_current = game;
				_removed.Clear();
				_sessionRows.Clear();

				if (game == null)
				{
					DetailPanel.Visibility = Visibility.Collapsed;
					EmptyHint.Visibility = Visibility.Visible;
					return;
				}

				DetailPanel.Visibility = Visibility.Visible;
				EmptyHint.Visibility = Visibility.Collapsed;

				HeaderText.Text = game.Name;
				SourceText.Text = game.Source;

				NameBox.Text = game.Name;

				int imported = game.ImportedPlaytimeSeconds;
				HoursBox.Text = (imported / 3600).ToString(CultureInfo.InvariantCulture);
				MinutesBox.Text = (imported % 3600 / 60).ToString(CultureInfo.InvariantCulture);

				LastPlayedBox.Text = game.ImportedLastPlayedUtc?
					.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;

				foreach (var session in game.Sessions.OrderByDescending(s => s.StartedAt))
					_sessionRows.Add(new SessionRow(session));

				_dirty = false;
				UpdateInfo();
			}
			finally
			{
				_loading = false;
				UpdateButtons();
			}
		}

		private void UpdateInfo()
		{
			if (_current == null) return;

			int tracked = _sessionRows.Sum(r => r.Session.DurationSeconds);
			SessionsSummary.Text = _sessionRows.Count == 0
				? "No tracked sessions."
				: $"{_sessionRows.Count} session(s), {Game.FormatDuration(tracked)} tracked by LaunchPad";

			PlaytimeHint.Text = $"Added on top of the tracked sessions. Total playtime shown in LaunchPad: {Game.FormatDuration(ReadImportedSeconds() + tracked)}";

			LastPlayedHint.Text = _current.Sessions.Count > 0
				? $"Tracked last play: {_current.LastPlayedFormatted.ToLowerInvariant()}. The later of the two dates is used."
				: "Shown in the Library and Quick Launch.";
		}

		private void UpdateButtons()
		{
			SaveButton.IsEnabled = _dirty;
			RevertButton.IsEnabled = _dirty;
		}

		private void MarkDirty()
		{
			if (_loading || _current == null) return;
			_dirty = true;
			UpdateInfo();
			UpdateButtons();
		}

		private void Field_Changed(object sender, TextChangedEventArgs e) => MarkDirty();

		private static bool TryNumber(string text, out int value)
		{
			var trimmed = text.Trim();
			if (trimmed.Length == 0) { value = 0; return true; }
			return int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out value);
		}

		private int ReadImportedSeconds()
		{
			if (!TryNumber(HoursBox.Text, out int h) || !TryNumber(MinutesBox.Text, out int m)) return 0;
			long total = (long)h * 3600 + (long)m * 60;
			return total > int.MaxValue ? int.MaxValue : (int)total;
		}

		/// <summary>A mezők értékét a játékra írja és menti. Hamis, ha valami érvénytelen.</summary>
		private bool Commit()
		{
			if (_current == null) return true;

			var name = NameBox.Text.Trim();
			if (name.Length == 0)
			{
				Warn("The name can't be empty.");
				NameBox.Focus();
				return false;
			}

			if (!TryNumber(HoursBox.Text, out int hours) || !TryNumber(MinutesBox.Text, out int minutes)
				|| ((long)hours * 3600 + (long)minutes * 60) > int.MaxValue)
			{
				Warn("Hours and minutes must be whole numbers.");
				HoursBox.Focus();
				return false;
			}

			DateTime? lastPlayed = null;
			var lastText = LastPlayedBox.Text.Trim();
			if (lastText.Length > 0)
			{
				if (!DateTime.TryParseExact(lastText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
				{
					Warn("The date must look like 2026-03-27 (year-month-day).");
					LastPlayedBox.Focus();
					return false;
				}

				// Délre tesszük, hogy az időzóna-váltás se billentse át másik napra.
				lastPlayed = DateTime.SpecifyKind(date.Date.AddHours(12), DateTimeKind.Local).ToUniversalTime();
			}

			_current.Name = name;
			_current.ImportedPlaytimeSeconds = (int)((long)hours * 3600 + (long)minutes * 60);
			_current.ImportedLastPlayedUtc = lastPlayed;

			foreach (var session in _removed)
				_current.Sessions.Remove(session);
			_removed.Clear();

			_current.RefreshStats();
			_gameService.Save();

			HeaderText.Text = _current.Name;
			_dirty = false;
			UpdateInfo();
			UpdateButtons();
			return true;
		}

		private void Warn(string text) =>
			MessageBox.Show(this, text, "LaunchPad", MessageBoxButton.OK, MessageBoxImage.Warning);

		// -------------------------------------------------------------------
		// GOMBOK
		// -------------------------------------------------------------------

		private void Save_Click(object sender, RoutedEventArgs e) => Commit();

		private void Revert_Click(object sender, RoutedEventArgs e) => Load(_current);

		private void Today_Click(object sender, RoutedEventArgs e) =>
			LastPlayedBox.Text = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

		private void ClearLastPlayed_Click(object sender, RoutedEventArgs e) => LastPlayedBox.Text = string.Empty;

		private void DeleteSession_Click(object sender, RoutedEventArgs e)
		{
			if (sender is not FrameworkElement { DataContext: SessionRow row }) return;

			_sessionRows.Remove(row);
			_removed.Add(row.Session);
			MarkDirty();
		}

		private void Digits_PreviewTextInput(object sender, TextCompositionEventArgs e)
		{
			e.Handled = !e.Text.All(char.IsDigit);
		}

		private void Close_Click(object sender, RoutedEventArgs e) => Close();

		private void OnWindowClosing(object? sender, CancelEventArgs e)
		{
			if (!ResolveUnsavedChanges())
				e.Cancel = true;
		}
	}
}
