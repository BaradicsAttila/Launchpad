using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LaunchPad.Helpers;
using LaunchPad.Model;
using LaunchPad.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.View
{
	/// <summary>
	/// "What to play?" oldal: ha nem tudod, mit nyiss meg, három módon dönthetsz:
	///  - Wheel: szerencsekerék (a keréken 10 véletlen játék, a közepén a SPIN),
	///  - Swipe: Tinder-szerű pakli (jobbra = játszom, balra = kihagy, felfelé = kedvenc),
	///  - Dice: gyors kockadobás (a játékok gyorsan pörögnek, aztán lassulva megáll egyen).
	/// A készletet (összes / kedvencek / sosem játszott / rég nem játszott) a chipekkel lehet szűrni.
	/// </summary>
	public partial class PickGameView : UserControl
	{
		// ---- kerék
		private const double WheelCenter = 220;
		private const double WheelRadius = 214;

		// Ennyi játékig kerül név a szeletekre; fölötte (pl. 80 játék) csak színes szeletek látszanak.
		private const int MaxLabeledSegments = 40;

		// ---- kocka
		private const int RollTicks = 24;

		// ---- swipe
		private const double SwipeThreshold = 130;

		private sealed class CardParts
		{
			public Border Root = null!;
			public Border PlayStamp = null!;
			public Border SkipStamp = null!;
			public Border FavStamp = null!;
		}

		private enum SwipeAction { Skip, Play, Favourite }

		private readonly Random _rng = new();
		private readonly GameService _gameService = null!;
		private readonly GameLauncher _launcher = null!;
		private readonly SettingsService _settings = null!;

		// "Picked this session": a legutóbbi döntések (csak amíg az app fut)
		private const int HistorySize = 4;
		private readonly ObservableCollection<Game> _history = new();

		private enum PoolKind { All, Favourites, Recent, Never, Lately, Custom }

		private bool _ready;

		// kerék
		private List<Game> _wheelGames = new();
		private readonly List<Path> _segmentOverlays = new();
		private double _wheelAngle;
		private bool _spinning;

		// kocka
		private DispatcherTimer? _rollTimer;
		private int _rollTick;
		private Game? _rollFinal;
		private Game? _rollLast;
		private bool _rolling;

		// eredmény (kerék / kocka)
		private Game? _result;

		// swipe
		private List<Game> _deck = new();
		private int _deckIndex;
		private CardParts? _topCard;
		private TranslateTransform _cardMove = new();
		private RotateTransform _cardTilt = new();
		private bool _dragging;
		private bool _cardBusy;
		private Point _dragStart;

		public PickGameView()
		{
			InitializeComponent();

			// A Wheel / Swipe / Dice választó háttere átúszik a kiválasztott gombra.
			SlideIndicator.Attach(ModeHost, ModeThumb, new[] { ModeWheel, ModeSwipe, ModeDice });

			// A tervezőben (Visual Studio designer) nincs DI konténer.
			if (DesignerProperties.GetIsInDesignMode(this)) return;

			_gameService = App.ServiceProvider.GetRequiredService<GameService>();
			_launcher = App.ServiceProvider.GetRequiredService<GameLauncher>();
			_settings = App.ServiceProvider.GetRequiredService<SettingsService>();
			RecentList.ItemsSource = _history;

			Unloaded += (_, _) => StopRoll();

			_ready = true;
			Rebuild();
		}

		// -------------------------------------------------------------------
		// KÉSZLET + MÓDOK
		// -------------------------------------------------------------------

		private PoolKind CurrentPool =>
			PoolFav.IsChecked == true ? PoolKind.Favourites
			: PoolRecent.IsChecked == true ? PoolKind.Recent
			: PoolNever.IsChecked == true ? PoolKind.Never
			: PoolLately.IsChecked == true ? PoolKind.Lately
			: PoolCustom.IsChecked == true ? PoolKind.Custom
			: PoolKind.All;

		private List<Game> GetPool() => GetPool(CurrentPool);

		/// <summary>A kiválasztott készlet MINDEN játéka (a kerékre is az összes kerül, nincs felső korlát).</summary>
		private List<Game> GetPool(PoolKind kind)
		{
			var playable = _gameService.Games.Where(PickPools.IsPlayable);

			switch (kind)
			{
				case PoolKind.Favourites:
					return playable.Where(PickPools.IsFavourite).ToList();
				case PoolKind.Recent:
					return playable.Where(PickPools.IsRecent).ToList();
				case PoolKind.Never:
					return playable.Where(PickPools.IsNever).ToList();
				case PoolKind.Lately:
					return playable.Where(PickPools.IsNotLately).ToList();
				case PoolKind.Custom:
					var keys = new HashSet<string>(_settings.Current.PickCustomGamePaths, StringComparer.OrdinalIgnoreCase);
					return playable.Where(g => keys.Contains(PickPools.KeyOf(g))).ToList();
				default:
					return playable.ToList();
			}
		}

		private static string Describe(PoolKind kind) => kind switch
		{
			PoolKind.Favourites => "Every game you starred.",
			PoolKind.Recent => $"Games you played in the last {PickPools.RecentDays} days.",
			PoolKind.Never => "Games that have no session yet.",
			PoolKind.Lately => $"Games you have not touched for {PickPools.LatelyDays}+ days, or never.",
			PoolKind.Custom => "Your own hand-picked list. It is saved, so you only set it up once.",
			_ => "Every game in your library.",
		};

		private void UpdatePoolCounts()
		{
			CountAll.Text = GetPool(PoolKind.All).Count.ToString();
			CountFav.Text = GetPool(PoolKind.Favourites).Count.ToString();
			CountRecent.Text = GetPool(PoolKind.Recent).Count.ToString();
			CountNever.Text = GetPool(PoolKind.Never).Count.ToString();
			CountLately.Text = GetPool(PoolKind.Lately).Count.ToString();
			CountCustom.Text = GetPool(PoolKind.Custom).Count.ToString();
		}

		private void Mode_Checked(object sender, RoutedEventArgs e)
		{
			if (_ready) Rebuild();
		}

		private void Pool_Checked(object sender, RoutedEventArgs e)
		{
			if (_ready) Rebuild();
		}

		private void EditPool_Click(object sender, RoutedEventArgs e)
		{
			var window = new PickPoolEditorWindow();
			if (Window.GetWindow(this) is { IsVisible: true } owner)
				window.Owner = owner;

			if (window.ShowDialog() == true)
				Rebuild();
		}

		/// <summary>Az "In the pool" sor: a készlet első játékai ikonként.</summary>
		private void UpdatePreview(List<Game> pool)
		{
			PoolPreviewLabel.Text = $"IN THE POOL  ·  {pool.Count}";
			PoolPreview.ItemsSource = pool
				.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
				.Take(24)
				.ToList();
		}

		private void RememberPick(Game game)
		{
			_history.Remove(game);
			_history.Insert(0, game);
			while (_history.Count > HistorySize)
				_history.RemoveAt(_history.Count - 1);

			RecentEmpty.Visibility = _history.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		}

		/// <summary>Mód- vagy készletváltás után mindent újraépít.</summary>
		private void Rebuild()
		{
			StopRoll();

			var kind = CurrentPool;
			bool wheel = ModeWheel.IsChecked == true;
			bool swipe = ModeSwipe.IsChecked == true;
			bool dice = ModeDice.IsChecked == true;

			var pool = GetPool(kind);
			UpdatePoolCounts();
			UpdatePreview(pool);

			PoolDescription.Text = Describe(kind);
			EditPoolButton.Visibility = kind == PoolKind.Custom ? Visibility.Visible : Visibility.Collapsed;
			PoolCountText.Text = pool.Count == 1 ? "1 game in the pool" : $"{pool.Count} games in the pool";

			bool enough = pool.Count >= (swipe ? 1 : 2);
			EmptyBox.Visibility = enough ? Visibility.Collapsed : Visibility.Visible;
			EmptyEditButton.Visibility = kind == PoolKind.Custom ? Visibility.Visible : Visibility.Collapsed;
			EmptyHint.Text = kind == PoolKind.Custom
				? (pool.Count == 0
					? "Your custom list is empty. Add the games you want to pick from."
					: "Add at least two games to your custom list to use the wheel or the dice.")
				: "Not enough games here. Try another category.";

			WheelDiceHost.Visibility = enough && !swipe ? Visibility.Visible : Visibility.Collapsed;
			SwipeHost.Visibility = enough && swipe ? Visibility.Visible : Visibility.Collapsed;
			if (!enough) return;

			// Kerék: bal oldalt a kerék, jobbra a kártya. Kocka: csak a kártya, középen.
			WheelBox.Visibility = wheel ? Visibility.Visible : Visibility.Collapsed;
			LeftCol.Width = wheel ? new GridLength(3, GridUnitType.Star) : new GridLength(0);
			RightCol.Width = wheel ? new GridLength(2, GridUnitType.Star) : new GridLength(1, GridUnitType.Star);
			RollButton.Visibility = dice ? Visibility.Visible : Visibility.Collapsed;
			RollButton.IsEnabled = true;

			if (wheel) BuildWheel(pool);
			else if (swipe) BuildDeck(pool);

			ClearResult(wheel ? "Spin the wheel and your game shows up here." : "Roll the dice and your game shows up here.");
		}

		// -------------------------------------------------------------------
		// EREDMÉNY-KÁRTYA (kerék + kocka)
		// -------------------------------------------------------------------

		private void ClearResult(string hint)
		{
			_result = null;
			ResultKicker.Text = "NOT DECIDED YET";
			ResultIcon.Source = null;
			ResultPlaceholder.Visibility = Visibility.Visible;
			ResultName.Text = "?";
			ResultInfo.Text = hint;
			ResultActions.Visibility = Visibility.Collapsed;
		}

		private void ShowResult(Game game, bool final)
		{
			ResultPlaceholder.Visibility = Visibility.Collapsed;
			ResultIcon.Source = game.Icon;
			ResultName.Text = game.Name;
			ResultInfo.Text = DescribeGame(game);

			if (!final)
			{
				ResultKicker.Text = "ROLLING...";
				return;
			}

			_result = game;
			RememberPick(game);
			PopIn();
			ResultKicker.Text = "YOUR PICK";
			ResultActions.Visibility = Visibility.Visible;
			RollButton.Visibility = Visibility.Collapsed;
			AgainButton.Content = ModeWheel.IsChecked == true ? "Spin again" : "Roll again";
			UpdateFavButton();
		}

		/// <summary>A végleges találat kis "felugró" animációval jelenik meg.</summary>
		private void PopIn()
		{
			var duration = TimeSpan.FromMilliseconds(380);
			var ease = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut };

			ResultScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.86, 1, duration) { EasingFunction = ease });
			ResultScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.86, 1, duration) { EasingFunction = ease });
			ResultBody.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(250)));
		}

		private static string DescribeGame(Game game)
		{
			string played = game.LastPlayedUtc.HasValue ? game.LastPlayedLabel : "Never played";
			string time = game.TotalPlaytimeSeconds > 0 ? $"{game.TotalPlaytimeFormatted} total" : "no playtime yet";
			return $"{game.Platform}  ·  {played}  ·  {time}";
		}

		private void UpdateFavButton()
		{
			if (_result == null) return;
			FavButton.Content = _result.IsFavourite ? "Remove favourite" : "Add to favourites";
		}

		private async void Play_Click(object sender, RoutedEventArgs e)
		{
			if (_result != null) await LaunchGameAsync(_result);
		}

		private void Fav_Click(object sender, RoutedEventArgs e)
		{
			if (_result == null) return;

			_result.IsFavourite = !_result.IsFavourite;
			UpdateFavButton();
			UpdatePoolCounts();
		}

		private void Again_Click(object sender, RoutedEventArgs e)
		{
			if (ModeWheel.IsChecked == true) Spin();
			else Roll();
		}

		private async Task LaunchGameAsync(Game game)
		{
			try
			{
				await _launcher.LaunchWithFeedbackAsync(game);
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"[Pick] Indítási hiba: {ex.Message}");
			}
		}

		// -------------------------------------------------------------------
		// SZERENCSEKERÉK
		// -------------------------------------------------------------------

		private static Point WheelPoint(double degrees)
		{
			double rad = degrees * Math.PI / 180.0;
			return new Point(WheelCenter + WheelRadius * Math.Sin(rad), WheelCenter - WheelRadius * Math.Cos(rad));
		}

		private void BuildWheel(List<Game> pool)
		{
			WheelCanvas.Children.Clear();
			_segmentOverlays.Clear();
			WheelRotate.BeginAnimation(RotateTransform.AngleProperty, null);
			WheelRotate.Angle = 0;
			_wheelAngle = 0;
			_spinning = false;
			SpinButton.IsEnabled = true;

			// A készlet MINDEN játéka a keréken van, véletlen sorrendben.
			_wheelGames = pool.OrderBy(_ => _rng.Next()).ToList();
			int n = _wheelGames.Count;
			if (n < 2) return;

			double step = 360.0 / n;

			// Sok szeletnél kisebb betű, később már név sincs (csak színes szeletek) és vékonyabb vonalak.
			bool showLabels = n <= MaxLabeledSegments;
			double fontSize = n <= 8 ? 15 : n <= 14 ? 13 : n <= 22 ? 11 : n <= 30 ? 9.5 : 8.5;
			double labelInner = n <= 14 ? 72 : n <= 24 ? 82 : 96;
			double lineWidth = n <= 24 ? 2 : n <= 60 ? 1 : 0.5;

			// Külső gyűrű
			var rim = new Ellipse { Width = 440, Height = 440, StrokeThickness = 6, Fill = Brushes.Transparent };
			rim.SetResourceReference(Shape.StrokeProperty, "AppFontColorSecondary");
			WheelCanvas.Children.Add(rim);

			for (int i = 0; i < n; i++)
			{
				double a0 = i * step, a1 = (i + 1) * step;

				var geometry = new StreamGeometry();
				using (var ctx = geometry.Open())
				{
					ctx.BeginFigure(new Point(WheelCenter, WheelCenter), true, true);
					ctx.LineTo(WheelPoint(a0), true, false);
					ctx.ArcTo(WheelPoint(a1), new Size(WheelRadius, WheelRadius), 0, step > 180, SweepDirection.Clockwise, true, false);
				}
				geometry.Freeze();

				var segment = new Path { Data = geometry, StrokeThickness = lineWidth };
				segment.SetResourceReference(Shape.FillProperty, "AppBackgroundPrimary");
				segment.SetResourceReference(Shape.StrokeProperty, "AppBackgroundSecondary");
				WheelCanvas.Children.Add(segment);

				var overlay = new Path { Data = geometry, Opacity = ShadeFor(i, n), IsHitTestVisible = false };
				overlay.SetResourceReference(Shape.FillProperty, "AppFontColorSecondary");
				WheelCanvas.Children.Add(overlay);
				_segmentOverlays.Add(overlay);

				if (showLabels)
					WheelCanvas.Children.Add(CreateLabel(_wheelGames[i].Name, (i + 0.5) * step, fontSize, labelInner));
			}
		}

		/// <summary>A név a szelet közepén, sugárirányban fekszik; a bal oldalon megfordítjuk, hogy olvasható maradjon.</summary>
		private static UIElement CreateLabel(string name, double centerAngle, double fontSize, double inner)
		{
			double width = WheelRadius - inner - 14;
			double height = Math.Ceiling(fontSize * 1.7);
			double direction = centerAngle - 90;          // WPF: 0° = jobbra, óramutató szerint
			bool flipped = centerAngle > 180;

			var text = new TextBlock
			{
				Text = name,
				FontSize = fontSize,
				FontWeight = FontWeights.SemiBold,
				TextTrimming = TextTrimming.CharacterEllipsis,
				VerticalAlignment = VerticalAlignment.Center,
				TextAlignment = flipped ? TextAlignment.Right : TextAlignment.Left,
			};
			text.SetResourceReference(TextBlock.ForegroundProperty, "AppFontColorPrimary");

			var holder = new Grid { Width = width, Height = height };
			holder.Children.Add(text);

			Canvas.SetLeft(holder, WheelCenter);
			Canvas.SetTop(holder, WheelCenter - height / 2);

			var transform = new TransformGroup();
			if (flipped)
			{
				transform.Children.Add(new TranslateTransform(-(inner + width), 0));
				transform.Children.Add(new RotateTransform(direction + 180, 0, height / 2));
			}
			else
			{
				transform.Children.Add(new TranslateTransform(inner, 0));
				transform.Children.Add(new RotateTransform(direction, 0, height / 2));
			}
			holder.RenderTransform = transform;

			return holder;
		}

		private void Spin_Click(object sender, RoutedEventArgs e) => Spin();

		private void ShuffleWheel_Click(object sender, RoutedEventArgs e)
		{
			if (_spinning) return;

			BuildWheel(GetPool());
			ClearResult("Spin the wheel and your game shows up here.");
		}

		private void Spin()
		{
			if (_spinning || _wheelGames.Count < 2) return;

			_spinning = true;
			SpinButton.IsEnabled = false;
			ResultActions.Visibility = Visibility.Collapsed;
			ResultKicker.Text = "SPINNING...";

			RestoreShades();   // az előző nyertes kiemelése megszűnik

			int n = _wheelGames.Count;
			double step = 360.0 / n;

			// Előbb eldöntjük a nyertest, utána úgy pörgetjük, hogy a mutató alatt álljon meg.
			int winner = _rng.Next(n);
			double offset = step * (0.15 + 0.70 * _rng.NextDouble());
			double targetMod = ((360 - (winner * step + offset)) % 360 + 360) % 360;
			double currentMod = ((_wheelAngle % 360) + 360) % 360;
			double delta = (targetMod - currentMod + 360) % 360;
			double newAngle = _wheelAngle + 360 * (5 + _rng.Next(3)) + delta;

			var animation = new DoubleAnimation(_wheelAngle, newAngle, TimeSpan.FromSeconds(5.5))
			{
				EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
			};
			animation.Completed += (_, _) =>
			{
				WheelRotate.BeginAnimation(RotateTransform.AngleProperty, null);
				WheelRotate.Angle = newAngle;
				_wheelAngle = newAngle;
				_spinning = false;
				SpinButton.IsEnabled = true;

				if (winner < _segmentOverlays.Count)
					_segmentOverlays[winner].Opacity = 0.95;

				ShowResult(_wheelGames[winner], final: true);
			};

			WheelRotate.BeginAnimation(RotateTransform.AngleProperty, animation);
		}

		private void RestoreShades()
		{
			for (int i = 0; i < _segmentOverlays.Count; i++)
				_segmentOverlays[i].Opacity = ShadeFor(i, _segmentOverlays.Count);
		}

		private static readonly double[] Shades = { 0.26, 0.44, 0.35 };

		/// <summary>Két árnyalat váltakozik; páratlan szeletszámnál az utolsó egy harmadikat kap, így sosem lesz két egyforma egymás mellett.</summary>
		private static double ShadeFor(int index, int count)
		{
			int slot = index % 2;
			if (count % 2 == 1 && index == count - 1) slot = 2;
			return Shades[slot];
		}

		// -------------------------------------------------------------------
		// KOCKADOBÁS
		// -------------------------------------------------------------------

		private void Roll_Click(object sender, RoutedEventArgs e) => Roll();

		private void Roll()
		{
			var pool = GetPool();
			if (_rolling || pool.Count < 2) return;

			_rolling = true;
			_rollFinal = pool[_rng.Next(pool.Count)];
			_rollLast = null;
			_rollTick = 0;

			RollButton.IsEnabled = false;
			ResultActions.Visibility = Visibility.Collapsed;

			_rollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
			_rollTimer.Tick += (_, _) =>
			{
				_rollTick++;

				if (_rollTick >= RollTicks)
				{
					StopRoll();
					ShowResult(_rollFinal!, final: true);
					return;
				}

				Game shown;
				do { shown = pool[_rng.Next(pool.Count)]; }
				while (ReferenceEquals(shown, _rollLast));

				_rollLast = shown;
				ShowResult(shown, final: false);

				// Egyre lassabb: a végére már jól látszik, mi jön.
				_rollTimer!.Interval = TimeSpan.FromMilliseconds(40 + _rollTick * _rollTick * 0.8);
			};
			_rollTimer.Start();
		}

		private void StopRoll()
		{
			_rolling = false;
			if (_rollTimer != null)
			{
				_rollTimer.Stop();
				_rollTimer = null;
			}
		}

		// -------------------------------------------------------------------
		// SWIPE (Tinder-szerű pakli)
		// -------------------------------------------------------------------

		private void BuildDeck(List<Game> pool)
		{
			_deck = pool.OrderBy(_ => _rng.Next()).ToList();
			_deckIndex = 0;
			SwipeStatus.Text = "Drag the card: right to play, left to skip, up to add to favourites.";
			ShowDeck();
		}

		private void ShuffleDeck_Click(object sender, RoutedEventArgs e) => BuildDeck(GetPool());

		private void ShowDeck()
		{
			TopCardHost.Children.Clear();
			NextCardHost.Children.Clear();
			_topCard = null;

			bool done = _deckIndex >= _deck.Count;
			SwipeDone.Visibility = done ? Visibility.Visible : Visibility.Collapsed;
			SwipeButtons.Visibility = done ? Visibility.Collapsed : Visibility.Visible;
			if (done) return;

			// A mögötte lévő kártya kicsit kisebb és halványabb.
			if (_deckIndex + 1 < _deck.Count)
			{
				var next = BuildCard(_deck[_deckIndex + 1]);
				next.Root.RenderTransformOrigin = new Point(0.5, 0);
				next.Root.RenderTransform = new ScaleTransform(0.94, 0.94);
				next.Root.Opacity = 0.6;
				next.Root.IsHitTestVisible = false;
				NextCardHost.Children.Add(next.Root);
			}

			_topCard = BuildCard(_deck[_deckIndex]);
			_cardMove = new TranslateTransform();
			_cardTilt = new RotateTransform();
			_topCard.Root.RenderTransformOrigin = new Point(0.5, 1.0);
			_topCard.Root.RenderTransform = new TransformGroup { Children = { _cardTilt, _cardMove } };
			TopCardHost.Children.Add(_topCard.Root);
		}

		private CardParts BuildCard(Game game)
		{
			var root = new Border
			{
				CornerRadius = new CornerRadius(18),
				Padding = new Thickness(22),
				BorderThickness = new Thickness(1),
				Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.45, Color = Colors.Black },
			};
			root.SetResourceReference(Border.BackgroundProperty, "AppBackgroundPrimary");
			root.SetResourceReference(Border.BorderBrushProperty, "AppBorderColorSecondary");

			var iconTile = new Border { Height = 280, CornerRadius = new CornerRadius(14), Padding = new Thickness(26) };
			iconTile.SetResourceReference(Border.BackgroundProperty, "AppBackgroundSecondary");
			var image = new Image { Source = game.Icon, Stretch = Stretch.Uniform };
			RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
			iconTile.Child = image;

			var name = new TextBlock
			{
				Text = game.Name,
				FontSize = 26,
				FontWeight = FontWeights.SemiBold,
				TextTrimming = TextTrimming.CharacterEllipsis,
				Margin = new Thickness(0, 22, 0, 0),
			};
			name.SetResourceReference(TextBlock.ForegroundProperty, "AppFontColorPrimary");

			var info1 = new TextBlock { Text = $"{game.Platform}  ·  {(game.LastPlayedUtc.HasValue ? game.LastPlayedLabel : "Never played")}", FontSize = 13, Opacity = 0.7, Margin = new Thickness(0, 6, 0, 0) };
			info1.SetResourceReference(TextBlock.ForegroundProperty, "AppFontColorPrimary");
			var info2 = new TextBlock { Text = game.TotalPlaytimeSeconds > 0 ? $"{game.TotalPlaytimeFormatted} played in total" : "No playtime yet", FontSize = 13, Opacity = 0.7, Margin = new Thickness(0, 2, 0, 0) };
			info2.SetResourceReference(TextBlock.ForegroundProperty, "AppFontColorPrimary");

			var stack = new StackPanel();
			stack.Children.Add(iconTile);
			stack.Children.Add(name);
			stack.Children.Add(info1);
			stack.Children.Add(info2);

			var parts = new CardParts { Root = root };
			parts.PlayStamp = BuildStamp("PLAY", Brushes.LimeGreen, HorizontalAlignment.Left, -14);
			parts.SkipStamp = BuildStamp("SKIP", new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)), HorizontalAlignment.Right, 14);
			parts.FavStamp = BuildStamp("FAVOURITE", new SolidColorBrush(Color.FromRgb(0xFF, 0xC8, 0x57)), HorizontalAlignment.Center, 0);

			var grid = new Grid();
			grid.Children.Add(stack);
			grid.Children.Add(parts.PlayStamp);
			grid.Children.Add(parts.SkipStamp);
			grid.Children.Add(parts.FavStamp);
			root.Child = grid;

			return parts;
		}

		private static Border BuildStamp(string text, Brush color, HorizontalAlignment align, double angle)
		{
			return new Border
			{
				Opacity = 0,
				IsHitTestVisible = false,
				HorizontalAlignment = align,
				VerticalAlignment = VerticalAlignment.Top,
				Margin = new Thickness(14, 22, 14, 0),
				Padding = new Thickness(12, 3, 12, 3),
				BorderBrush = color,
				BorderThickness = new Thickness(3),
				CornerRadius = new CornerRadius(8),
				RenderTransformOrigin = new Point(0.5, 0.5),
				RenderTransform = new RotateTransform(angle),
				Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
				Child = new TextBlock
				{
					Text = text,
					Foreground = color,
					FontSize = 22,
					FontWeight = FontWeights.Bold,
				},
			};
		}

		// ---- húzás egérrel

		private void CardArea_MouseDown(object sender, MouseButtonEventArgs e)
		{
			if (_topCard == null || _cardBusy) return;

			_dragging = true;
			_dragStart = e.GetPosition(CardArea);
			CardArea.CaptureMouse();
		}

		private void CardArea_MouseMove(object sender, MouseEventArgs e)
		{
			if (!_dragging || _topCard == null) return;

			var p = e.GetPosition(CardArea);
			double dx = p.X - _dragStart.X;
			double dy = p.Y - _dragStart.Y;

			_cardMove.X = dx;
			_cardMove.Y = dy * 0.4;
			_cardTilt.Angle = dx / 18;

			bool upward = dy < -40 && Math.Abs(dx) < 90;
			_topCard.PlayStamp.Opacity = upward ? 0 : Math.Clamp(dx / 110, 0, 1);
			_topCard.SkipStamp.Opacity = upward ? 0 : Math.Clamp(-dx / 110, 0, 1);
			_topCard.FavStamp.Opacity = upward ? Math.Clamp(-dy / 140, 0, 1) : 0;
		}

		private void CardArea_MouseUp(object sender, MouseButtonEventArgs e)
		{
			if (!_dragging) return;

			_dragging = false;
			CardArea.ReleaseMouseCapture();
			if (_topCard == null) return;

			var p = e.GetPosition(CardArea);
			double dx = p.X - _dragStart.X;
			double dy = p.Y - _dragStart.Y;

			if (dx > SwipeThreshold) Decide(SwipeAction.Play);
			else if (dx < -SwipeThreshold) Decide(SwipeAction.Skip);
			else if (dy < -SwipeThreshold && Math.Abs(dx) < 90) Decide(SwipeAction.Favourite);
			else SpringBack();
		}

		private void SpringBack()
		{
			if (_topCard == null) return;

			var duration = TimeSpan.FromMilliseconds(180);
			var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

			_cardMove.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, duration) { EasingFunction = ease });
			_cardMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, duration) { EasingFunction = ease });
			_cardTilt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, duration) { EasingFunction = ease });

			_topCard.PlayStamp.Opacity = 0;
			_topCard.SkipStamp.Opacity = 0;
			_topCard.FavStamp.Opacity = 0;
		}

		// ---- gombok

		private void Skip_Click(object sender, RoutedEventArgs e) => Decide(SwipeAction.Skip);
		private void SwipePlay_Click(object sender, RoutedEventArgs e) => Decide(SwipeAction.Play);
		private void SwipeFav_Click(object sender, RoutedEventArgs e) => Decide(SwipeAction.Favourite);

		/// <summary>A kártya kirepül a megfelelő irányba, majd végrehajtjuk a döntést és jön a következő.</summary>
		private void Decide(SwipeAction action)
		{
			if (_topCard == null || _cardBusy || _deckIndex >= _deck.Count) return;

			_cardBusy = true;
			var game = _deck[_deckIndex];
			var parts = _topCard;

			// A bélyeg teljes erővel látszik repülés közben.
			parts.PlayStamp.Opacity = action == SwipeAction.Play ? 1 : 0;
			parts.SkipStamp.Opacity = action == SwipeAction.Skip ? 1 : 0;
			parts.FavStamp.Opacity = action == SwipeAction.Favourite ? 1 : 0;

			var duration = TimeSpan.FromMilliseconds(260);
			var ease = new CubicEase { EasingMode = EasingMode.EaseIn };

			DoubleAnimation toX = new(action == SwipeAction.Play ? 800 : action == SwipeAction.Skip ? -800 : _cardMove.X, duration) { EasingFunction = ease };
			DoubleAnimation toY = new(action == SwipeAction.Favourite ? -700 : _cardMove.Y, duration) { EasingFunction = ease };
			DoubleAnimation tilt = new(action == SwipeAction.Play ? 20 : action == SwipeAction.Skip ? -20 : 0, duration) { EasingFunction = ease };
			DoubleAnimation fade = new(0, duration);

			fade.Completed += (_, _) =>
			{
				_cardBusy = false;

				switch (action)
				{
					case SwipeAction.Play:
						SwipeStatus.Text = $"Launching {game.Name}...";
						RememberPick(game);
						_ = LaunchGameAsync(game);
						break;
					case SwipeAction.Favourite:
						game.IsFavourite = true;
						UpdatePoolCounts();
						SwipeStatus.Text = $"{game.Name} is now in your favourites.";
						break;
					default:
						SwipeStatus.Text = $"Skipped {game.Name}.";
						break;
				}

				_deckIndex++;
				ShowDeck();
			};

			_cardMove.BeginAnimation(TranslateTransform.XProperty, toX);
			_cardMove.BeginAnimation(TranslateTransform.YProperty, toY);
			_cardTilt.BeginAnimation(RotateTransform.AngleProperty, tilt);
			parts.Root.BeginAnimation(UIElement.OpacityProperty, fade);
		}
	}
}
