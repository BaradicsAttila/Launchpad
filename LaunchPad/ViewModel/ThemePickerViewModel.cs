using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LaunchPad.Model;
using LaunchPad.Services;
using LaunchPad.View;

namespace LaunchPad.ViewModel
{
	/// <summary>
	/// A téma-választó (ThemePicker) adatai. A Settings oldal és az első indításkori ablak is ezt használja.
	/// A témát azonnal alkalmazza és menti, így az egész app élőben átszíneződik.
	/// </summary>
	public partial class ThemePickerViewModel : ObservableObject
	{
		private readonly SettingsService _settings;

		public ObservableCollection<ThemeOption> Themes { get; } = new();

		public ThemePickerViewModel(SettingsService settings)
		{
			_settings = settings;
			Rebuild();
		}

		/// <summary>Újraépíti a kártyákat (téma-szerkesztés vagy alaphelyzet után).</summary>
		public void Rebuild()
		{
			Themes.Clear();

			string current = _settings.Current.ThemeName;

			foreach (var preset in ThemePreset.Presets)
			{
				Themes.Add(new ThemeOption(preset, isCustom: false, hasColors: true)
				{
					IsSelected = string.Equals(preset.Name, current, StringComparison.OrdinalIgnoreCase)
				});
			}

			var custom = _settings.Current.CustomTheme;
			Themes.Add(new ThemeOption(custom ?? ThemePreset.Placeholder, isCustom: true, hasColors: custom != null)
			{
				IsSelected = string.Equals(current, ThemePreset.CustomName, StringComparison.OrdinalIgnoreCase)
			});
		}

		[RelayCommand]
		private void SelectTheme(ThemeOption? option)
		{
			if (option == null) return;

			// Üres Custom kártya: nincs mit alkalmazni, előbb meg kell csinálni a témát.
			if (option.IsCustom && !option.HasColors)
			{
				Customize();
				return;
			}

			_settings.ApplyTheme(option.Preset);

			foreach (var t in Themes)
				t.IsSelected = ReferenceEquals(t, option);
		}

		[RelayCommand]
		private void Customize()
		{
			var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);

			var editor = new ThemeEditorWindow();
			if (owner != null && owner.IsVisible) editor.Owner = owner;
			editor.ShowDialog();

			// Mentés vagy mégse után is újraépítjük: a kártyák állapota így biztosan helyes.
			Rebuild();
		}
	}
}
