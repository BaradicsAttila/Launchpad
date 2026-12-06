using System;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using LaunchPad.Model;
using LaunchPad.ViewModel;

namespace LaunchPad.Services
{
	/// <summary>
	/// A tálca (tray) ikon és a jobb klikkes menü. Bal klikk = az ablak megnyitása.
	/// A játékidő-követés (GameProcessMonitor) a háttérben fut tovább, amíg a processz él,
	/// ez a szolgáltatás csak a megjelenítésért felel: a menü fejlécében látszik, mit játszol éppen.
	/// </summary>
	public sealed class TrayService : IDisposable
	{
		private const int QuickLaunchInMenu = 5;

		private readonly SettingsService _settings;
		private readonly NowPlayingViewModel _nowPlaying;

		private TaskbarIcon? _icon;
		private ContextMenu? _menu;
		private bool _refreshQueued;
		private bool _disposed;

		public TrayService(SettingsService settings, NowPlayingViewModel nowPlaying)
		{
			_settings = settings;
			_nowPlaying = nowPlaying;
		}

		/// <summary>A UI szálról hívandó (App.StartAsync).</summary>
		public void Initialize()
		{
			if (_icon != null || _disposed) return;

			var image = new BitmapImage(new Uri("pack://application:,,,/Resources/Images/Lp_Ikon.png"));
			image.Freeze();

			_menu = new ContextMenu
			{
				Style = (Style)Application.Current.Resources["TrayContextMenuStyle"]
			};

			_icon = new TaskbarIcon
			{
				ToolTipText = "LaunchPad",
				IconSource = image,
				ContextMenu = _menu,
				NoLeftClickDelay = true,
				LeftClickCommand = new RelayCommand(OpenMainWindow),
			};

			// Kódból létrehozott ikonnál kell: nincs vizuális fa, ami létrehozná.
			// Az "efficiency mode" ki van kapcsolva: nem akarjuk, hogy a Windows lelassítsa a
			// háttérben futó processz-figyelést.
			_icon.ForceCreate(enablesEfficiencyMode: false);

			_nowPlaying.RunningGames.CollectionChanged += OnListChanged;
			_nowPlaying.QuickLaunchGames.CollectionChanged += OnListChanged;

			Refresh();
		}

		/// <summary>Az első alkalommal, amikor az ablak a tálcára kerül, egy buborék elmondja, mi történt.</summary>
		public void ShowHiddenHintOnce()
		{
			if (_icon == null || _settings.Current.TrayHintShown) return;

			_settings.Current.TrayHintShown = true;
			_settings.Save();

			try
			{
				_icon.ShowNotification(
					"LaunchPad is still running",
					"It keeps tracking your playtime from the tray. Click the icon to open it, right-click for more.");
			}
			catch { /* a buborék csak extra */ }
		}

		// -------------------------------------------------------------------
		// MENÜ
		// -------------------------------------------------------------------

		private void OnListChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRefresh();

		private void QueueRefresh()
		{
			if (_refreshQueued || _disposed) return;
			_refreshQueued = true;

			Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
			{
				_refreshQueued = false;
				Refresh();
			}));
		}

		private void Refresh()
		{
			if (_menu == null || _icon == null || _disposed) return;

			var running = _nowPlaying.RunningGames.ToList();
			var recent = _nowPlaying.QuickLaunchGames.Where(g => !g.IsRunning).Take(QuickLaunchInMenu).ToList();

			_menu.Items.Clear();

			_menu.Items.Add(CreateStatusHeader(running));
			_menu.Items.Add(CreateSeparator());
			_menu.Items.Add(CreateItem("Open LaunchPad", OpenMainWindow, bold: true));

			if (recent.Count > 0)
			{
				_menu.Items.Add(CreateSeparator());
				_menu.Items.Add(CreateSectionLabel("QUICK LAUNCH"));
				foreach (var game in recent)
				{
					var captured = game;
					_menu.Items.Add(CreateItem($"\u25B6  {game.Name}", () => _nowPlaying.LaunchCommand.Execute(captured)));
				}
			}

			_menu.Items.Add(CreateSeparator());
			_menu.Items.Add(CreateItem("Settings", OpenSettings));
			_menu.Items.Add(CreateItem("Exit", ExitApplication));

			string tip = running.Count switch
			{
				0 => "LaunchPad",
				1 => $"LaunchPad - playing: {running[0].Name}",
				_ => $"LaunchPad - playing: {running[0].Name} +{running.Count - 1}",
			};
			_icon.ToolTipText = tip.Length > 120 ? tip[..120] : tip;
		}

		private static FrameworkElement CreateStatusHeader(System.Collections.Generic.List<Game> running)
		{
			var dot = new Ellipse
			{
				Width = 8,
				Height = 8,
				VerticalAlignment = VerticalAlignment.Center,
				Fill = running.Count > 0 ? Brushes.LimeGreen : new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)),
			};

			string text = running.Count switch
			{
				0 => "Not playing",
				1 => $"Playing: {running[0].Name}",
				_ => $"Playing: {running[0].Name} +{running.Count - 1}",
			};

			var label = new TextBlock
			{
				Text = text,
				FontSize = 12,
				Margin = new Thickness(8, 0, 0, 0),
				MaxWidth = 220,
				TextTrimming = TextTrimming.CharacterEllipsis,
				VerticalAlignment = VerticalAlignment.Center,
			};
			label.SetResourceReference(TextBlock.ForegroundProperty, "AppFontColorPrimary");
			label.SetResourceReference(TextBlock.FontFamilyProperty, "AppFontFamily");

			return new StackPanel
			{
				Orientation = Orientation.Horizontal,
				Margin = new Thickness(12, 8, 12, 8),
				Focusable = false,
				Children = { dot, label },
			};
		}

		private static FrameworkElement CreateSectionLabel(string text)
		{
			var label = new TextBlock
			{
				Text = text,
				FontSize = 10,
				FontWeight = FontWeights.SemiBold,
				Opacity = 0.5,
				Margin = new Thickness(12, 4, 12, 2),
			};
			label.SetResourceReference(TextBlock.ForegroundProperty, "AppFontColorPrimary");
			label.SetResourceReference(TextBlock.FontFamilyProperty, "AppFontFamily");
			return label;
		}

		private static FrameworkElement CreateSeparator()
		{
			var line = new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4) };
			line.SetResourceReference(Border.BackgroundProperty, "AppBorderColorSecondary");
			return line;
		}

		private static MenuItem CreateItem(string header, Action action, bool bold = false)
		{
			var item = new MenuItem
			{
				Header = header,
				Style = (Style)Application.Current.Resources["TrayMenuItemStyle"],
				FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
			};
			item.Click += (_, _) => action();
			return item;
		}

		// -------------------------------------------------------------------
		// MŰVELETEK
		// -------------------------------------------------------------------

		private static void OpenMainWindow() => (Application.Current as App)?.ShowMainWindow();
		private static void OpenSettings() => (Application.Current as App)?.OpenSettings();
		private static void ExitApplication() => (Application.Current as App)?.ExitApplication();

		public void Dispose()
		{
			if (_disposed) return;
			_disposed = true;

			_nowPlaying.RunningGames.CollectionChanged -= OnListChanged;
			_nowPlaying.QuickLaunchGames.CollectionChanged -= OnListChanged;

			try { _icon?.Dispose(); } catch { }
			_icon = null;
		}
	}
}
