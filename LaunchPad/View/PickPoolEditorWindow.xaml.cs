using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LaunchPad.Helpers;
using LaunchPad.Model;
using LaunchPad.Services;
using LaunchPad.ViewModel;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.View
{
	/// <summary>
	/// A "What to play?" oldal Custom listájának szerkesztője (a Per-game behavior ablak mintájára).
	/// Gyors hozzáadás gombok (kedvencek, nemrég játszott, ...) + játékonkénti kapcsoló.
	/// A Mentés a Settings.json-ba írja a listát (AppSettings.PickCustomGamePaths), a Mégse eldobja a módosítást.
	/// </summary>
	public partial class PickPoolEditorWindow : Window
	{
		private readonly SettingsService _settings;
		private readonly List<PoolGameRow> _rows;
		private readonly ListCollectionView _view;
		private bool _bulk;

		public PickPoolEditorWindow()
		{
			InitializeComponent();

			var gameService = App.ServiceProvider.GetRequiredService<GameService>();
			_settings = App.ServiceProvider.GetRequiredService<SettingsService>();

			var saved = new HashSet<string>(_settings.Current.PickCustomGamePaths, StringComparer.OrdinalIgnoreCase);

			_rows = gameService.Games
				.Where(PickPools.IsPlayable)
				.Select(g => new PoolGameRow(g) { IsSelected = saved.Contains(PickPools.KeyOf(g)) })
				.ToList();

			foreach (var row in _rows)
				row.PropertyChanged += (_, _) => UpdateCount();

			_view = new ListCollectionView(_rows);
			_view.SortDescriptions.Add(new SortDescription(nameof(PoolGameRow.Name), ListSortDirection.Ascending));
			_view.Filter = item => item is PoolGameRow row && Matches(row);

			GameList.ItemsSource = _view;

			AddRecentButton.ToolTip = $"Games you played in the last {PickPools.RecentDays} days";
			AddLatelyButton.ToolTip = $"Games not played for {PickPools.LatelyDays}+ days, or never";

			UpdateCount();
		}

		private bool Matches(PoolGameRow row)
		{
			var text = SearchBox?.Text.Trim() ?? string.Empty;
			if (text.Length == 0) return true;

			return CultureInfo.CurrentCulture.CompareInfo.IndexOf(
				row.Name ?? string.Empty, text,
				CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
		}

		private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => _view?.Refresh();

		private void UpdateCount()
		{
			if (_bulk || _rows == null) return;

			int selected = _rows.Count(r => r.IsSelected);
			CountText.Text = $"{selected} of {_rows.Count} selected";
		}

		/// <summary>Egy sorra kattintva a kapcsoló átbillen (a kapcsolóra kattintás maga kezeli a saját eseményét).</summary>
		private void Row_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
		{
			if (sender is FrameworkElement { DataContext: PoolGameRow row })
				row.IsSelected = !row.IsSelected;
		}

		// -------------------------------------------------------------------
		// GYORS HOZZÁADÁS
		// -------------------------------------------------------------------

		private void AddWhere(Func<Game, bool> predicate)
		{
			_bulk = true;
			try
			{
				foreach (var row in _rows.Where(r => predicate(r.Game)))
					row.IsSelected = true;
			}
			finally
			{
				_bulk = false;
			}

			UpdateCount();
		}

		private void AddFavourites_Click(object sender, RoutedEventArgs e) => AddWhere(PickPools.IsFavourite);
		private void AddRecent_Click(object sender, RoutedEventArgs e) => AddWhere(PickPools.IsRecent);
		private void AddNever_Click(object sender, RoutedEventArgs e) => AddWhere(PickPools.IsNever);
		private void AddLately_Click(object sender, RoutedEventArgs e) => AddWhere(PickPools.IsNotLately);
		private void AddEvery_Click(object sender, RoutedEventArgs e) => AddWhere(_ => true);

		private void Clear_Click(object sender, RoutedEventArgs e)
		{
			_bulk = true;
			try
			{
				foreach (var row in _rows)
					row.IsSelected = false;
			}
			finally
			{
				_bulk = false;
			}

			UpdateCount();
		}

		// -------------------------------------------------------------------
		// MENTÉS / MÉGSE
		// -------------------------------------------------------------------

		private void Save_Click(object sender, RoutedEventArgs e)
		{
			var rowKeys = new HashSet<string>(_rows.Select(r => PickPools.KeyOf(r.Game)), StringComparer.OrdinalIgnoreCase);

			var result = _rows
				.Where(r => r.IsSelected)
				.Select(r => PickPools.KeyOf(r.Game))
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.ToList();

			// Az épp nem elérhető (törölt / kizárt) játékok korábbi bejegyzései nem vesznek el.
			result.AddRange(_settings.Current.PickCustomGamePaths.Where(p => !rowKeys.Contains(p)));

			_settings.Current.PickCustomGamePaths = result;
			_settings.Save();

			DialogResult = true;
		}

		private void Cancel_Click(object sender, RoutedEventArgs e)
		{
			DialogResult = false;
		}
	}
}
