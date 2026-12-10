using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using LaunchPad.Services;
using LaunchPad.ViewModel;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.View
{
	/// <summary>
	/// Játékonkénti Play-viselkedés (Default / Automatic / Ask / None) egy listában,
	/// a sor végén lévő 3 ponttal pedig a teljes "Set gaming modes..." ablak, mint a Libraryban.
	/// </summary>
	public partial class PerGameBehaviorWindow : Window
	{
		private readonly GameModeService _modes;
		private readonly ObservableCollection<GameBehaviorRow> _rows = new();
		private readonly ListCollectionView _view;

		public PerGameBehaviorWindow()
		{
			InitializeComponent();

			var gameService = App.ServiceProvider.GetRequiredService<GameService>();
			_modes = App.ServiceProvider.GetRequiredService<GameModeService>();

			foreach (var game in gameService.Games.Where(g => !g.IsExcluded))
				_rows.Add(new GameBehaviorRow(game));

			_view = new ListCollectionView(_rows);
			_view.SortDescriptions.Add(new SortDescription(nameof(GameBehaviorRow.Name), ListSortDirection.Ascending));
			_view.Filter = item => item is GameBehaviorRow row && Matches(row);

			GameList.ItemsSource = _view;
		}

		private bool Matches(GameBehaviorRow row)
		{
			var text = SearchBox?.Text.Trim() ?? string.Empty;
			if (text.Length == 0) return true;

			return CultureInfo.CurrentCulture.CompareInfo.IndexOf(
				row.Name ?? string.Empty, text,
				CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
		}

		private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => _view?.Refresh();

		/// <summary>A 3 pontos gomb bal kattintásra is megnyitja a menüt (mint a Libraryban).</summary>
		private void More_Click(object sender, RoutedEventArgs e)
		{
			if (sender is not Button { ContextMenu: { } menu } button) return;

			menu.PlacementTarget = button;
			menu.Placement = PlacementMode.Bottom;
			menu.HorizontalOffset = button.ActualWidth - menu.Width;
			menu.IsOpen = true;
		}

		private void SetGamingModes_Click(object sender, RoutedEventArgs e)
		{
			if (sender is not MenuItem item) return;
			if (ItemsControl.ItemsControlFromItemContainer(item) is not ContextMenu
				{ PlacementTarget: FrameworkElement { DataContext: GameBehaviorRow row } }) return;

			var window = new GameModeWindow(row.Game, GameModeWindowMode.Edit, _modes, this);
			if (window.ShowDialog() != true) return;

			// Ugyanaz, mint a Library "Set gaming modes..." menüpontja.
			row.Game.LaunchBehaviorOverride = window.SelectedBehavior;
			_modes.ApplyChoice(row.Game, window.SelectedToolIds, window.StartSteam);

			row.Refresh();   // a chipek mutassák az új állapotot
		}

		private void Close_Click(object sender, RoutedEventArgs e) => Close();
	}
}
