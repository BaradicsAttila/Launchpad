using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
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
		private readonly SettingsService _settings;
		private readonly NowPlayingViewModel _nowPlaying;
		private readonly UpdateService _updates;

		private TaskbarIcon? _icon;
		private System.Drawing.Icon? _trayIcon;
		private ContextMenu? _menu;
		private bool _refreshQueued;
		private bool _disposed;
		private UpdateState _lastUpdateState;

		public TrayService(SettingsService settings, NowPlayingViewModel nowPlaying, UpdateService updates)
		{
			_settings = settings;
			_nowPlaying = nowPlaying;
			_updates = updates;
		}

		/// <summary>A UI szálról hívandó (App.StartAsync).</summary>
		public void Initialize()
		{
			if (_icon != null || _disposed) return;

			_menu = new ContextMenu
			{
				Style = (Style)Application.Current.Resources["TrayContextMenuStyle"]
			};

			_icon = new TaskbarIcon
			{
				ToolTipText = "LaunchPad",
				ContextMenu = _menu,
				NoLeftClickDelay = true,
				LeftClickCommand = new RelayCommand(OpenMainWindow),
			};

			// A tálca-ikont a PNG-ből ténylegesen a tálca méretére (16/20/24 px) skálázott, valódi
			// System.Drawing.Icon-ként adjuk át: ez megbízhatóbb, mint a nagy PNG-t az IconSource-ra bízni.
			_trayIcon = CreateTrayIcon();
			if (_trayIcon != null)
			{
				_icon.Icon = _trayIcon;
			}
			else
			{
				var image = new BitmapImage(new Uri("pack://application:,,,/Resources/Images/Lp_Ikon.png"));
				image.Freeze();
				_icon.IconSource = image;
			}

			// Kódból létrehozott ikonnál kell: nincs vizuális fa, ami létrehozná.
			// Az "efficiency mode" ki van kapcsolva: nem akarjuk, hogy a Windows lelassítsa a
			// háttérben futó processz-figyelést.
			_icon.ForceCreate(enablesEfficiencyMode: false);

			_nowPlaying.RunningGames.CollectionChanged += OnListChanged;
			_updates.PropertyChanged += OnUpdatesChanged;

			Refresh();
		}

		private const int SM_CXSMICON = 49;

		[DllImport("user32.dll")]
		private static extern int GetSystemMetrics(int nIndex);

		[DllImport("user32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool DestroyIcon(IntPtr hIcon);

		/// <summary>
		/// A Lp_Ikon.png-ből a tálca ikonméretére (SM_CXSMICON: 16 px 100%-os skálázásnál) skálázott ikont készít.
		/// Null, ha valami nem sikerül - ilyenkor az IconSource tartalék él.
		/// </summary>
		private static System.Drawing.Icon? CreateTrayIcon()
		{
			try
			{
				var info = Application.GetResourceStream(new Uri("pack://application:,,,/Resources/Images/Lp_Ikon.png"));
				if (info == null) return null;

				int size = GetSystemMetrics(SM_CXSMICON);
				if (size < 16) size = 16;

				using var stream = info.Stream;
				using var source = new System.Drawing.Bitmap(stream);
				using var scaled = new System.Drawing.Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);

				using (var g = System.Drawing.Graphics.FromImage(scaled))
				{
					g.Clear(System.Drawing.Color.Transparent);
					g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
					g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
					g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
					g.DrawImage(source, 0, 0, size, size);
				}

				IntPtr hIcon = scaled.GetHicon();
				try
				{
					// A Clone saját másolatot készít, így az eredeti handle felszabadítható.
					using var temp = System.Drawing.Icon.FromHandle(hIcon);
					return (System.Drawing.Icon)temp.Clone();
				}
				finally
				{
					DestroyIcon(hIcon);
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[TrayService] Tálca-ikon létrehozása sikertelen: {ex.Message}");
				return null;
			}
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

		/// <summary>Az UpdateService állapota változott: csak akkor frissítjük a menüt, ha tényleg más lett az állapot.</summary>
		private void OnUpdatesChanged(object? sender, PropertyChangedEventArgs e)
		{
			var state = _updates.State;
			if (state == _lastUpdateState) return;
			_lastUpdateState = state;

			QueueRefresh();

			// Ha az ablak nem látszik (tray), egy buborék szól, hogy kész a frissítés.
			if (state == UpdateState.ReadyToRestart && Application.Current.MainWindow is not { IsVisible: true })
			{
				try
				{
					_icon?.ShowNotification(
						"LaunchPad update ready",
						$"Version {_updates.LatestVersion} is downloaded. Right-click the tray icon and choose Restart to update, or it installs the next time you start LaunchPad.");
				}
				catch { /* a buborék csak extra */ }
			}
		}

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

			_menu.Items.Clear();
			_menu.Items.Add(CreateStatusHeader(running));
			_menu.Items.Add(CreateSeparator());
			if (_updates.State == UpdateState.ReadyToRestart)
				_menu.Items.Add(CreateItem($"Restart to update to v{_updates.LatestVersion}", _updates.ApplyAndRestart));
			_menu.Items.Add(CreateItem("Open LaunchPad", OpenMainWindow, bold: true));
			_menu.Items.Add(CreateItem("Exit", ExitApplication));

			string tip = running.Count switch
			{
				0 => "LaunchPad",
				1 => $"LaunchPad - playing: {running[0].Name}",
				_ => $"LaunchPad - playing: {running[0].Name} +{running.Count - 1}",
			};
			_icon.ToolTipText = tip.Length > 120 ? tip[..120] : tip;
		}

		/// <summary>
		/// A menü tetején lévő, nem kattintható státuszsor. Valódi MenuItem (saját stílussal), nem sima elem:
		/// a WPF a nem-MenuItem elemeket alapértelmezett stílusú MenuItem-be csomagolja, az okozta a "lyukakat".
		/// </summary>
		private static MenuItem CreateStatusHeader(System.Collections.Generic.List<Game> running)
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

			return new MenuItem
			{
				Header = new StackPanel
				{
					Orientation = Orientation.Horizontal,
					Children = { dot, label },
				},
				Style = (Style)Application.Current.Resources["TrayStatusItemStyle"],
			};
		}

		private static Separator CreateSeparator() => new()
		{
			Style = (Style)Application.Current.Resources["TraySeparatorStyle"],
		};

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
			_updates.PropertyChanged -= OnUpdatesChanged;

			try { _icon?.Dispose(); } catch { }
			_icon = null;

			try { _trayIcon?.Dispose(); } catch { }
			_trayIcon = null;
		}
	}
}
