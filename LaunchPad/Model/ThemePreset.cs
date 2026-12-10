using System;
using System.Collections.Generic;
using System.Linq;

namespace LaunchPad.Model
{
	/// <summary>
	/// Egy téma: az app 10 színe. A preset-ek fixek, az egyéni (Custom) téma az AppSettings.CustomTheme-ben él.
	/// </summary>
	public sealed record ThemePreset(
		string Name,
		string FontColorPrimary,
		string FontColorSecondary,
		string BorderColorPrimary,
		string BorderColorSecondary,
		string MenuBackgroundPrimary,
		string MenuBackgroundSecondary,
		string BackgroundPrimary,
		string BackgroundSecondary,
		string TitlebarBackground,
		string SelectedMenuItemBackground)
	{
		public const string CustomName = "Custom";
		public const string DefaultName = "Amethyst";

		public void ApplyTo(AppSettings s)
		{
			s.FontColorPrimary = FontColorPrimary;
			s.FontColorSecondary = FontColorSecondary;
			s.BorderColorPrimary = BorderColorPrimary;
			s.BorderColorSecondary = BorderColorSecondary;
			s.MenuBackgroundPrimary = MenuBackgroundPrimary;
			s.MenuBackgroundSecondary = MenuBackgroundSecondary;
			s.BackgroundPrimary = BackgroundPrimary;
			s.BackgroundSecondary = BackgroundSecondary;
			s.TitlebarBackground = TitlebarBackground;
			s.SelectedMenuItemBackground = SelectedMenuItemBackground;
		}

		public static ThemePreset FromSettings(string name, AppSettings s) => new(
			name,
			s.FontColorPrimary,
			s.FontColorSecondary,
			s.BorderColorPrimary,
			s.BorderColorSecondary,
			s.MenuBackgroundPrimary,
			s.MenuBackgroundSecondary,
			s.BackgroundPrimary,
			s.BackgroundSecondary,
			s.TitlebarBackground,
			s.SelectedMenuItemBackground);

		/// <summary>A nevet nem nézi, csak a 10 színt (kis/nagybetű nélkül).</summary>
		public bool SameColors(ThemePreset other)
		{
			static bool Eq(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

			return Eq(FontColorPrimary, other.FontColorPrimary)
				&& Eq(FontColorSecondary, other.FontColorSecondary)
				&& Eq(BorderColorPrimary, other.BorderColorPrimary)
				&& Eq(BorderColorSecondary, other.BorderColorSecondary)
				&& Eq(MenuBackgroundPrimary, other.MenuBackgroundPrimary)
				&& Eq(MenuBackgroundSecondary, other.MenuBackgroundSecondary)
				&& Eq(BackgroundPrimary, other.BackgroundPrimary)
				&& Eq(BackgroundSecondary, other.BackgroundSecondary)
				&& Eq(TitlebarBackground, other.TitlebarBackground)
				&& Eq(SelectedMenuItemBackground, other.SelectedMenuItemBackground);
		}

		public static ThemePreset? Find(string? name) =>
			Presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

		/// <summary>Az "üres" Custom kártya előnézete, amíg a felhasználó nem készített sajátot.</summary>
		public static ThemePreset Placeholder { get; } = new(
			CustomName, "#CCCCCC", "#9AA4B2", "#5B6573", "#262626",
			"#0F0F10", "#141415", "#1E1E1F", "#19191A", "#3F3F42", "#409AA4B2");

		// Sorrend: a Window háttere = BackgroundSecondary, a kártyák/panelek = BackgroundPrimary,
		// az oldalmenü + címsor = MenuBackgroundPrimary, a menü panelei = MenuBackgroundSecondary.
		public static IReadOnlyList<ThemePreset> Presets { get; } = new List<ThemePreset>
		{
			new(DefaultName, "#CCCCCC", "#8A6BE2", "#5A3BB2", "#222222",
				"#111119", "#15151C", "#1F1F1F", "#1A1A1A", "#444444", "#408A2BE2"),

			// Emerald: élénk zöld akcentus szinte fekete alapon
			new("Emerald", "#D4D8D5", "#1ED760", "#148A3F", "#282828",
				"#0A0A0A", "#101010", "#181818", "#121212", "#2F2F2F", "#401ED760"),

			// Headspace Warmth: napsárga akcentus, narancs gombok, meleg barna alapok
			new("Headspace Warmth", "#E6DCCF", "#FBD84A", "#E06A1B", "#2E251D",
				"#120E0B", "#17120E", "#241D16", "#1A1511", "#4A3C30", "#40FBD84A"),

			// Asana Peach: barackos korall akcentus, semleges szenes alapok
			new("Asana Peach", "#DCD8D6", "#FF9F8A", "#E0604F", "#333437",
				"#151617", "#1A1B1D", "#28292C", "#1E1F21", "#45464A", "#40FF9F8A"),

			new("Amber", "#D8D2C8", "#FFB454", "#C27A1A", "#2A2418",
				"#14110C", "#191510", "#211D16", "#1B1812", "#443D30", "#40FFB454"),

			// Duolingo Amber: narancs-borostyán akcentus a Duolingo sötét módjának kékes-szürke alapjain
			new("Duolingo Amber", "#DDE3E6", "#FF9600", "#D97D00", "#37464F",
				"#0F181C", "#131F24", "#202F36", "#18262C", "#3C4C55", "#40FF9600"),

			new("Rose", "#DCD0D6", "#F472B6", "#BE3A84", "#2A1E25",
				"#140E12", "#191217", "#22191F", "#1C1419", "#473A42", "#40F472B6"),

			new("Graphite", "#D4D4D4", "#9AA4B2", "#5B6573", "#262626",
				"#0F0F10", "#141415", "#1E1E1F", "#19191A", "#3F3F42", "#409AA4B2"),
		};
	}
}
