
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace LaunchPad.Helpers
{
	public static class TextBoxHelper
	{
		public static string GetPlaceholder(DependencyObject obj) =>
			(string)obj.GetValue(PlaceholderProperty);

		public static void SetPlaceholder(DependencyObject obj, string value) =>
			obj.SetValue(PlaceholderProperty, value);

		public static readonly DependencyProperty PlaceholderProperty =
			DependencyProperty.RegisterAttached(
				"Placeholder",
				typeof(string),
				typeof(TextBoxHelper),
				new FrameworkPropertyMetadata(
					defaultValue: null,
					propertyChangedCallback: OnPlaceholderChanged)
				);

		private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			if (d is TextBox textBoxControl)
			{
				if (!textBoxControl.IsLoaded)
				{
					// Ensure that the events are not added multiple times
					textBoxControl.Loaded -= TextBoxControl_Loaded;
					textBoxControl.Loaded += TextBoxControl_Loaded;
				}

				// Először mindig leszedjük, hogy ne duplázódjon
				textBoxControl.TextChanged -= TextBoxControl_TextChanged;
				textBoxControl.GotKeyboardFocus -= TextBoxControl_GotKeyboardFocus;
				textBoxControl.LostKeyboardFocus -= TextBoxControl_LostKeyboardFocus;

				textBoxControl.TextChanged += TextBoxControl_TextChanged;
				textBoxControl.GotKeyboardFocus += TextBoxControl_GotKeyboardFocus;
				textBoxControl.LostKeyboardFocus += TextBoxControl_LostKeyboardFocus;

				// If the adorner exists, invalidate it to draw the current text
				if (GetOrCreateAdorner(textBoxControl, out PlaceholderAdorner adorner))
				{
					adorner.InvalidateVisual();
					UpdateAdornerVisibility(textBoxControl, textBoxControl.IsKeyboardFocused);
				}
			}
		}

		private static void TextBoxControl_Loaded(object sender, RoutedEventArgs e)
		{
			if (sender is TextBox textBoxControl)
			{
				textBoxControl.Loaded -= TextBoxControl_Loaded;
				UpdateAdornerVisibility(textBoxControl, textBoxControl.IsKeyboardFocused);
			}
		}

		private static void TextBoxControl_TextChanged(object sender, TextChangedEventArgs e)
		{
			if (sender is TextBox textBoxControl)
				UpdateAdornerVisibility(textBoxControl, textBoxControl.IsKeyboardFocused);
		}

		private static void TextBoxControl_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
		{
			if (sender is TextBox textBoxControl)
				UpdateAdornerVisibility(textBoxControl, hasFocus: true);
		}

		private static void TextBoxControl_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
		{
			if (sender is TextBox textBoxControl)
				UpdateAdornerVisibility(textBoxControl, hasFocus: false);
		}

		private static void UpdateAdornerVisibility(TextBox textBoxControl, bool hasFocus)
		{
			if (!GetOrCreateAdorner(textBoxControl, out PlaceholderAdorner adorner))
				return;

			// Csak akkor látszik, ha üres a mező ÉS nincs benne a fókusz
			adorner.Visibility = (textBoxControl.Text.Length == 0 && !hasFocus)
				? Visibility.Visible
				: Visibility.Hidden;
		}

		private static bool GetOrCreateAdorner(TextBox textBoxControl, out PlaceholderAdorner adorner)
		{
			// Get the adorner layer
			AdornerLayer layer = AdornerLayer.GetAdornerLayer(textBoxControl);

			// If null, it doesn't exist or the control's template isn't loaded
			if (layer == null)
			{
				adorner = null;
				return false;
			}

			// Layer exists, try to find the adorner
			adorner = layer.GetAdorners(textBoxControl)?.OfType<PlaceholderAdorner>().FirstOrDefault();

			// Adorner never added to control, so add it
			if (adorner == null)
			{
				adorner = new PlaceholderAdorner(textBoxControl);
				layer.Add(adorner);
			}

			return true;
		}

		public class PlaceholderAdorner : Adorner
		{
			public PlaceholderAdorner(TextBox textBox) : base(textBox)
			{
				// Ne nyelje el a kattintást, hogy az a TextBox-ig eljusson
				IsHitTestVisible = false;
			}

			protected override void OnRender(DrawingContext drawingContext)
			{
				TextBox textBoxControl = (TextBox)AdornedElement;

				string placeholderValue = TextBoxHelper.GetPlaceholder(textBoxControl);

				if (string.IsNullOrEmpty(placeholderValue))
					return;

				var placeholderBrush = ((Brush)Application.Current.Resources["AppFontColorPrimary"]).Clone();
				placeholderBrush.Opacity = 0.7;

				FormattedText text = new FormattedText(
											placeholderValue,
											System.Globalization.CultureInfo.CurrentCulture,
											textBoxControl.FlowDirection,
											new Typeface(textBoxControl.FontFamily,
														 textBoxControl.FontStyle,
														 textBoxControl.FontWeight,
														 textBoxControl.FontStretch),
											textBoxControl.FontSize,
											placeholderBrush,
											VisualTreeHelper.GetDpi(textBoxControl).PixelsPerDip);

				Point renderingOffset;

				if (textBoxControl.Template.FindName("PART_ContentHost", textBoxControl) is FrameworkElement part)
				{
					// A ContentHost pozíciója már tartalmazza a sablon külső paddingjét (alap sablon).
					// Ha a paddingje magán a ScrollViewer-en van (AppTextBox), azt külön hozzáadjuk -
					// a TextBox saját Padding-jét viszont NEM, különben kétszer számolódna.
					Point partPosition = part.TransformToAncestor(textBoxControl).Transform(new Point(0, 0));
					Thickness inner = (part as Control)?.Padding ?? new Thickness(0);

					double width = System.Math.Max(part.ActualWidth - inner.Left - inner.Right, 10);
					double height = System.Math.Max(part.ActualHeight - inner.Top - inner.Bottom, 10);

					text.MaxTextWidth = width;
					text.MaxTextHeight = height;

					double vertical = textBoxControl.VerticalContentAlignment == VerticalAlignment.Center
						? System.Math.Max((height - text.Height) / 2, 0)
						: 0;

					renderingOffset = new Point(partPosition.X + inner.Left, partPosition.Y + inner.Top + vertical);
				}
				else
				{
					text.MaxTextWidth = System.Math.Max(textBoxControl.ActualWidth - textBoxControl.Padding.Left - textBoxControl.Padding.Right, 10);
					text.MaxTextHeight = System.Math.Max(textBoxControl.ActualHeight, 10);
					renderingOffset = new Point(textBoxControl.Padding.Left, textBoxControl.Padding.Top);
				}

				drawingContext.DrawText(text, renderingOffset);
			}
		}
	}
}
