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

			new("Midnight", "#D0D7E2", "#5B9BFF", "#2F5FC4", "#1E2430",
				"#0D1117", "#11161D", "#161B22", "#12161C", "#2D333B", "#405B9BFF"),

			new("Emerald", "#CFD8D3", "#3DDC97", "#1F9D68", "#1F2623",
				"#0E1311", "#121816", "#1A201D", "#151A18", "#38413D", "#403DDC97"),

			new("Crimson", "#D6CFCF", "#FF5C6C", "#B8263A", "#2A1F21",
				"#130E0F", "#181112", "#211A1B", "#1B1415", "#453A3C", "#40FF5C6C"),

			new("Amber", "#D8D2C8", "#FFB454", "#C27A1A", "#2A2418",
				"#14110C", "#191510", "#211D16", "#1B1812", "#443D30", "#40FFB454"),

			new("Ocean", "#CFDADA", "#2DD4D4", "#178F8F", "#1C2626",
				"#0B1213", "#0F1819", "#162022", "#121A1B", "#334244", "#402DD4D4"),

			new("Rose", "#DCD0D6", "#F472B6", "#BE3A84", "#2A1E25",
				"#140E12", "#191217", "#22191F", "#1C1419", "#473A42", "#40F472B6"),

			new("Graphite", "#D4D4D4", "#9AA4B2", "#5B6573", "#262626",
				"#0F0F10", "#141415", "#1E1E1F", "#19191A", "#3F3F42", "#409AA4B2"),
		};
	}
}
