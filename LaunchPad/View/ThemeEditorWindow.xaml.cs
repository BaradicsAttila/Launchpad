using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using LaunchPad.Model;
using LaunchPad.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.View
{
	/// <summary>
	/// Egyéni téma szerkesztése. Minden módosítás élőben látszik az egész appon (előnézet),
	/// de csak a "Save theme" menti el - a Cancel / bezárás visszaállítja az eredeti témát.
	/// </summary>
	public partial class ThemeEditorWindow : Window
	{
		// (felirat, az AppSettings tulajdonság neve, van-e átlátszóság)
		private static readonly (string Label, string Key, bool Alpha)[] Fields =
		{
			("Text",                    nameof(AppSettings.FontColorPrimary),           false),
			("Accent",                  nameof(AppSettings.FontColorSecondary),         false),
			("Buttons & highlights",    nameof(AppSettings.BorderColorPrimary),         false),
			("Borders & separators",    nameof(AppSettings.BorderColorSecondary),       false),
			("Side menu & title bar",   nameof(AppSettings.MenuBackgroundPrimary),      false),
			("Menu panels",             nameof(AppSettings.MenuBackgroundSecondary),    false),
			("Window background",       nameof(AppSettings.BackgroundSecondary),        false),
			("Cards & panels",          nameof(AppSettings.BackgroundPrimary),          false),
			("Inputs & hover",          nameof(AppSettings.TitlebarBackground),         false),
			("Selection highlight",     nameof(AppSettings.SelectedMenuItemBackground), true),
		};

		private readonly SettingsService _settings;
		private readonly AppSettings _working = new();
		private readonly Dictionary<string, ColorField> _fields = new();
		private bool _saved;

		public ThemeEditorWindow()
		{
			InitializeComponent();

			_settings = App.ServiceProvider.GetRequiredService<SettingsService>();
			MaxHeight = SystemParameters.WorkArea.Height - 20;

			// Az aktuális színekből indulunk.
			ThemePreset.FromSettings(ThemePreset.CustomName, _settings.Current).ApplyTo(_working);

			foreach (var (label, key, alpha) in Fields)
			{
				var field = new ColorField(label, alpha);
				field.SetHex(GetValue(key));

				string capturedKey = key;
				field.Changed += (_, _) => OnFieldChanged(capturedKey, field.Hex);

				_fields[key] = field;
				FieldsHost.Children.Add(field);
			}

			foreach (var preset in ThemePreset.Presets)
			{
				var button = new Button
				{
					Content = preset.Name,
					Tag = preset,
					Height = 28,
					FontSize = 12,
					Padding = new Thickness(12, 0, 12, 0),
					Margin = new Thickness(0, 0, 6, 6),
					Style = (Style)FindResource("AppGhostButton"),
				};
				button.Click += Preset_Click;
				PresetsHost.Children.Add(button);
			}
		}

		private string GetValue(string key) =>
			(string)typeof(AppSettings).GetProperty(key)!.GetValue(_working)!;

		private void SetValue(string key, string value) =>
			typeof(AppSettings).GetProperty(key)!.SetValue(_working, value);

		private void OnFieldChanged(string key, string hex)
		{
			SetValue(key, hex);
			Preview();
		}

		private void Preview()
		{
			_settings.PreviewColors(ThemePreset.FromSettings(ThemePreset.CustomName, _working));
		}

		private void Preset_Click(object sender, RoutedEventArgs e)
		{
			if (sender is not Button { Tag: ThemePreset preset }) return;

			preset.ApplyTo(_working);
			foreach (var (key, field) in _fields)
				field.SetHex(GetValue(key));

			Preview();
		}

		private void Save_Click(object sender, RoutedEventArgs e)
		{
			_settings.ApplyTheme(ThemePreset.FromSettings(ThemePreset.CustomName, _working));
			_saved = true;
			DialogResult = true;
		}

		private void Cancel_Click(object sender, RoutedEventArgs e)
		{
			DialogResult = false;
		}

		protected override void OnClosing(CancelEventArgs e)
		{
			base.OnClosing(e);

			// Bezárás / Cancel / X: az előnézet elvetése.
			if (!_saved) _settings.RevertPreview();
		}
	}
}
