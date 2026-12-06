using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LaunchPad.View
{
	/// <summary>
	/// Egy színmező: felirat + színes négyzet (csúszkás választóval) + hex szövegmező.
	/// A Changed esemény csak felhasználói módosításkor sül el, a SetHex() nem váltja ki.
	/// </summary>
	public partial class ColorField : UserControl
	{
		private readonly bool _allowAlpha;
		private bool _updating;

		public string Hex { get; private set; } = "#000000";

		public event EventHandler? Changed;

		public ColorField(string label, bool allowAlpha)
		{
			InitializeComponent();

			_allowAlpha = allowAlpha;
			LabelText.Text = label;
			AlphaRow.Visibility = allowAlpha ? Visibility.Visible : Visibility.Collapsed;
			HexBox.MaxLength = allowAlpha ? 9 : 7;
		}

		/// <summary>Programból állítja a színt (nem váltja ki a Changed eseményt).</summary>
		public void SetHex(string hex)
		{
			if (TryParse(hex, out var color))
				Apply(color, raise: false);
		}

		private void Apply(Color color, bool raise, bool updateBox = true, bool updateSliders = true)
		{
			_updating = true;
			try
			{
				Hex = Format(color);
				Swatch.Background = new SolidColorBrush(color);

				if (updateBox) HexBox.Text = Hex;

				if (updateSliders)
				{
					SliderR.Value = color.R;
					SliderG.Value = color.G;
					SliderB.Value = color.B;
					SliderA.Value = color.A;
				}
			}
			finally
			{
				_updating = false;
			}

			if (raise) Changed?.Invoke(this, EventArgs.Empty);
		}

		private void Swatch_Click(object sender, MouseButtonEventArgs e)
		{
			PickerPopup.IsOpen = !PickerPopup.IsOpen;
		}

		private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
		{
			if (_updating) return;

			var color = Color.FromArgb(
				_allowAlpha ? (byte)SliderA.Value : (byte)255,
				(byte)SliderR.Value,
				(byte)SliderG.Value,
				(byte)SliderB.Value);

			Apply(color, raise: true, updateBox: true, updateSliders: false);
		}

		private void HexBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			if (_updating) return;

			// Gépelés közben csak akkor frissítünk, ha a szöveg már érvényes szín.
			if (TryParse(HexBox.Text, out var color))
				Apply(color, raise: true, updateBox: false);
		}

		private void HexBox_LostFocus(object sender, RoutedEventArgs e)
		{
			// Érvénytelen szöveg esetén visszaáll az utolsó jó értékre.
			_updating = true;
			HexBox.Text = Hex;
			_updating = false;
		}

		private string Format(Color c) => _allowAlpha
			? $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}"
			: $"#{c.R:X2}{c.G:X2}{c.B:X2}";

		private bool TryParse(string? text, out Color color)
		{
			color = default;
			if (string.IsNullOrWhiteSpace(text)) return false;

			try
			{
				if (ColorConverter.ConvertFromString(text.Trim()) is Color parsed)
				{
					if (!_allowAlpha) parsed.A = 255;
					color = parsed;
					return true;
				}
			}
			catch (FormatException) { }
			catch (NotSupportedException) { }

			return false;
		}
	}
}
