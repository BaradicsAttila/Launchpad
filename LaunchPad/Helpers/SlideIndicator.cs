using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LaunchPad.Helpers
{
	/// <summary>
	/// "Átúszó" kijelölés: egy háttér-elem (thumb) csúszik át a kiválasztott RadioButtonra
	/// ahelyett, hogy a kijelölés azonnal átugrana. Függőleges (LeftMenu) és vízszintes
	/// (szegmentált választó) elrendezésnél is működik, mert a pozíciót és a méretet is animálja.
	///
	/// Használat: a host egy Grid, benne előbb a thumb (Border), utána a RadioButtonok paneljét.
	/// </summary>
	public static class SlideIndicator
	{
		private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(300);

		public static void Attach(Panel host, FrameworkElement thumb, IEnumerable<RadioButton> items)
		{
			var radios = items.ToList();
			var move = new TranslateTransform();
			bool placed = false;

			thumb.RenderTransform = move;
			thumb.HorizontalAlignment = HorizontalAlignment.Left;
			thumb.VerticalAlignment = VerticalAlignment.Top;
			thumb.IsHitTestVisible = false;
			thumb.Opacity = 0;

			void Place(bool animate)
			{
				var target = radios.FirstOrDefault(r => r.IsChecked == true);
				if (target == null)
				{
					thumb.Opacity = 0;
					placed = false;
					return;
				}

				if (target.ActualWidth <= 0 || target.ActualHeight <= 0) return;   // még nincs elrendezve

				Point p;
				try { p = target.TranslatePoint(new Point(0, 0), host); }
				catch (InvalidOperationException) { return; }

				double w = target.ActualWidth, h = target.ActualHeight;

				if (!animate || !placed)
				{
					// Előbb leállítjuk az animációt, különben a helyi érték nem érvényesül.
					move.BeginAnimation(TranslateTransform.XProperty, null);
					move.BeginAnimation(TranslateTransform.YProperty, null);
					thumb.BeginAnimation(FrameworkElement.WidthProperty, null);
					thumb.BeginAnimation(FrameworkElement.HeightProperty, null);

					move.X = p.X;
					move.Y = p.Y;
					thumb.Width = w;
					thumb.Height = h;
					thumb.Opacity = 1;
					placed = true;
					return;
				}

				DoubleAnimation Make(double to) => new(to, Duration)
				{
					EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
				};

				move.BeginAnimation(TranslateTransform.XProperty, Make(p.X));
				move.BeginAnimation(TranslateTransform.YProperty, Make(p.Y));
				thumb.BeginAnimation(FrameworkElement.WidthProperty, Make(w));
				thumb.BeginAnimation(FrameworkElement.HeightProperty, Make(h));
			}

			foreach (var radio in radios)
				radio.Checked += (_, _) => Place(placed);

			host.Loaded += (_, _) => Place(false);
			host.SizeChanged += (_, _) => Place(false);

			// Tartalék: az első sikeres elrendezésig minden layout-frissítésnél újrapróbáljuk.
			EventHandler? once = null;
			once = (_, _) =>
			{
				Place(false);
				if (placed) host.LayoutUpdated -= once;
			};
			host.LayoutUpdated += once;
		}
	}
}
