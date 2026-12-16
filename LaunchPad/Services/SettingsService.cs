using System;
using System.Windows;
using System.Windows.Media;
using LaunchPad.Helpers;
using LaunchPad.Model;

namespace LaunchPad.Services
{
	public class SettingsService
	{
		private readonly SettingsStorage _storage;
		public AppSettings Current { get; private set; }

		public SettingsService(SettingsStorage storage)
		{
			_storage = storage;
			Current = _storage.LoadSettings();
			MigrateLegacySettings();
			NormalizeTheme();
			Apply(Current);
		}

		/// <summary>
		/// A régi "Hide LaunchPad when a game starts" kapcsoló (igen/nem) átvitele az új 3 állású beállításba.
		/// Igen -> HideToTray, nem -> KeepOpen. Egyszer fut le: utána a régi mező null, és ki sem íródik.
		/// </summary>
		private void MigrateLegacySettings()
		{
			if (Current.HideToTrayOnPlay is not bool legacy) return;

			Current.PlayWindowBehavior = legacy ? GamePlayWindowBehavior.HideToTray : GamePlayWindowBehavior.KeepOpen;
			Current.HideToTrayOnPlay = null;

			try { Save(); }
			catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[SettingsService] Migráció mentése: {ex.Message}"); }
		}

		/// <summary>
		/// Ha a Settings.json színei nem egyeznek a ThemeName-mel (pl. kézzel szerkesztett, vagy régi fájl),
		/// akkor a jelenlegi színek "Custom" témaként jelennek meg - így semmi nem vész el.
		/// </summary>
		private void NormalizeTheme()
		{
			var snapshot = ThemePreset.FromSettings(ThemePreset.CustomName, Current);
			var named = ThemePreset.Find(Current.ThemeName);

			if (named != null && named.SameColors(snapshot))
			{
				Current.ThemeName = named.Name;
				return;
			}

			if (string.Equals(Current.ThemeName, ThemePreset.CustomName, StringComparison.OrdinalIgnoreCase)
				&& Current.CustomTheme != null
				&& Current.CustomTheme.SameColors(snapshot))
				return;

			Current.ThemeName = ThemePreset.CustomName;
			Current.CustomTheme = snapshot;
		}

		private static SolidColorBrush ToBrush(string hex, string fallbackHex)
		{
			Color color;
			try
			{
				color = (Color)ColorConverter.ConvertFromString(hex);
			}
			catch (Exception)
			{
				// Elgépelt / hibás szín a Settings.json-ban ne vigye el az indulást.
				color = (Color)ColorConverter.ConvertFromString(fallbackHex);
			}

			var brush = new SolidColorBrush(color);
			brush.Freeze();
			return brush;
		}

		/// <summary>
		/// CSAK a témát (betűtípus, színek) alkalmazza az erőforrásokra a megadott beállításokból.
		/// A Current-et nem cseréli le: egy részlegesen kitöltött AppSettings (pl. előnézet)
		/// különben kitörölné a CustomGameFolders / ExcludedGamePaths listákat a következő mentésnél.
		/// </summary>
		public void Apply(AppSettings settings)
		{
			var dict = Application.Current.Resources;
			var defaults = new AppSettings();

			dict["AppFontFamily"] = new FontFamily(string.IsNullOrWhiteSpace(settings.FontFamily) ? defaults.FontFamily : settings.FontFamily);
			dict["AppFontColorPrimary"] = ToBrush(settings.FontColorPrimary, defaults.FontColorPrimary);
			dict["AppFontColorSecondary"] = ToBrush(settings.FontColorSecondary, defaults.FontColorSecondary);
			dict["AppBorderColorPrimary"] = ToBrush(settings.BorderColorPrimary, defaults.BorderColorPrimary);
			dict["AppBorderColorSecondary"] = ToBrush(settings.BorderColorSecondary, defaults.BorderColorSecondary);
			dict["AppMenuBackgroundPrimary"] = ToBrush(settings.MenuBackgroundPrimary, defaults.MenuBackgroundPrimary);
			dict["AppMenuBackgroundSecondary"] = ToBrush(settings.MenuBackgroundSecondary, defaults.MenuBackgroundSecondary);
			dict["AppBackgroundPrimary"] = ToBrush(settings.BackgroundPrimary, defaults.BackgroundPrimary);
			dict["AppBackgroundSecondary"] = ToBrush(settings.BackgroundSecondary, defaults.BackgroundSecondary);
			dict["AppTitlebarBackground"] = ToBrush(settings.TitlebarBackground, defaults.TitlebarBackground);
			dict["AppSelectedMenuItemBackground"] = ToBrush(settings.SelectedMenuItemBackground, defaults.SelectedMenuItemBackground);
		}

		public void Save()
		{
			_storage.SaveSettings(Current);
		}

		// -------------------------------------------------------------------
		// TÉMA
		// -------------------------------------------------------------------

		/// <summary>Téma kiválasztása és mentése. A "Custom" nevű téma a CustomTheme-be is bekerül.</summary>
		public void ApplyTheme(ThemePreset preset)
		{
			preset.ApplyTo(Current);
			Current.ThemeName = preset.Name;

			if (string.Equals(preset.Name, ThemePreset.CustomName, StringComparison.OrdinalIgnoreCase))
				Current.CustomTheme = preset with { Name = ThemePreset.CustomName };

			Apply(Current);
			Save();
		}

		/// <summary>Élő előnézet mentés nélkül (a téma-szerkesztő használja).</summary>
		public void PreviewColors(ThemePreset preset)
		{
			var temp = new AppSettings { FontFamily = Current.FontFamily };
			preset.ApplyTo(temp);
			Apply(temp);
		}

		/// <summary>Visszaállítja a mentett témát (az előnézet elvetése).</summary>
		public void RevertPreview() => Apply(Current);

		public void SetFont(string fontFamily)
		{
			Current.FontFamily = fontFamily;
			Apply(Current);
			Save();
		}

		// -------------------------------------------------------------------
		// ALAPHELYZET
		// -------------------------------------------------------------------

		/// <summary>
		/// A kinézet és a viselkedés beállításait alaphelyzetbe állítja. A játékmappák, a kizárt útvonalak
		/// és az "első indítás megtörtént" jelzők megmaradnak (azok nem "beállítások", hanem a könyvtár részei).
		/// </summary>
		public void ResetToDefaults()
		{
			var old = Current;

			var fresh = new AppSettings
			{
				CustomGameFolders = old.CustomGameFolders,
				CustomFolderLastScanUtc = old.CustomFolderLastScanUtc,
				ExcludedGamePaths = old.ExcludedGamePaths,
				PickCustomGamePaths = old.PickCustomGamePaths,
				FirstRunCompleted = old.FirstRunCompleted,
				InitialSetupCompleted = true,
				TrayHintShown = old.TrayHintShown,
				// A gaming modes beállításai a könyvtárhoz tartoznak, nem a kinézethez: megmaradnak.
				GameModeBehavior = old.GameModeBehavior,
				GameModeSetupCompleted = old.GameModeSetupCompleted,
				CustomGameModeApps = old.CustomGameModeApps,
			};

			Current = fresh;
			Apply(fresh);
			StartupHelper.Apply(fresh.StartupMode);
			Save();
		}
	}
}
