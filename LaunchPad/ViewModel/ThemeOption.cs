using System;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LaunchPad.Model;

namespace LaunchPad.ViewModel
{
	/// <summary>Egy téma-kártya a választóban (előnézeti színekkel).</summary>
	public partial class ThemeOption : ObservableObject
	{
		public ThemePreset Preset { get; }
		public string Name => Preset.Name;

		/// <summary>A "Custom" kártya.</summary>
		public bool IsCustom { get; }

		/// <summary>Hamis, ha a Custom kártya még üres (még nincs saját téma): "+" jel látszik rajta.</summary>
		public bool HasColors { get; }
		public bool ShowPlus => IsCustom && !HasColors;

		public Brush BackgroundBrush { get; }
		public Brush MenuBrush { get; }
		public Brush AccentBrush { get; }
		public Brush TextBrush { get; }

		[ObservableProperty]
		private bool isSelected;

		public ThemeOption(ThemePreset preset, bool isCustom, bool hasColors)
		{
			Preset = preset;
			IsCustom = isCustom;
			HasColors = hasColors;

			BackgroundBrush = Make(preset.BackgroundSecondary);
			MenuBrush = Make(preset.MenuBackgroundPrimary);
			AccentBrush = Make(preset.FontColorSecondary);
			TextBrush = Make(preset.FontColorPrimary);
		}

		private static Brush Make(string hex)
		{
			Color color;
			try { color = (Color)ColorConverter.ConvertFromString(hex); }
			catch (Exception) { color = Colors.Gray; }

			var brush = new SolidColorBrush(color);
			brush.Freeze();
			return brush;
		}
	}
}
