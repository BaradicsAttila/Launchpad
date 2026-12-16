using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace LaunchPad.Model
{
	/// <summary>Mi történjen a Windows indulásakor.</summary>
	public enum StartupMode
	{
		/// <summary>Ne induljon el a Windowsszal.</summary>
		Off,
		/// <summary>Induljon el, és nyíljon meg az ablak.</summary>
		Normal,
		/// <summary>Induljon el csendben, csak a tálcán (tray).</summary>
		Tray
	}

	/// <summary>Mi történjen a LaunchPad ablakával, amikor a Play gombbal elindítasz egy játékot.</summary>
	public enum GamePlayWindowBehavior
	{
		/// <summary>Csak indítsa a játékot, az ablak nyitva marad.</summary>
		KeepOpen,
		/// <summary>Indítás után az ablak a tálcára (tray) kerül, és ott marad.</summary>
		HideToTray,
		/// <summary>Indítás után az ablak a tálcára kerül, és a játék bezárásakor visszanyílik.</summary>
		HideAndRestore
	}

	public class AppSettings
	{
		public string FontFamily { get; set; } = "Segoe UI";
		public string FontColorPrimary { get; set; } = "#CCCCCC";
		public string FontColorSecondary { get; set; } = "#8A6BE2";
		public string BorderColorPrimary { get; set; } = "#5A3BB2";
		public string BorderColorSecondary { get; set; } = "#222222";
		public string MenuBackgroundPrimary { get; set; } = "#111119";
		public string MenuBackgroundSecondary { get; set; } = "#15151C";
		public string BackgroundPrimary { get; set; } = "#1F1F1F";
		public string BackgroundSecondary { get; set; } = "#1A1A1A";
		public string TitlebarBackground { get; set; } = "#444444";
		public string SelectedMenuItemBackground { get; set; } = "#408A2BE2";
		public List<string> CustomGameFolders { get; set; } = new();
		public Dictionary<string, DateTime> CustomFolderLastScanUtc { get; set; } = new();
		public List<string> ExcludedGamePaths { get; set; } = new();

		/// <summary>
		/// A "What to play?" oldal Custom listája: a benne lévő játékok exe útvonala (Game.Source).
		/// A listát a PickPoolEditorWindow szerkeszti, a kerék / swipe / kocka ebből dolgozik.
		/// </summary>
		public List<string> PickCustomGamePaths { get; set; } = new();

		/// <summary>
		/// Az első indításkori "custom mappák" ablak már megjelent. Enélkül, ha az első scan
		/// nem talált semmit (Games.Count == 0), az ablak MINDEN indításkor újra feljönne.
		/// </summary>
		public bool FirstRunCompleted { get; set; }

		// ---------------- ÚJ BEÁLLÍTÁSOK ----------------

		/// <summary>A kiválasztott téma neve (preset neve, vagy "Custom").</summary>
		public string ThemeName { get; set; } = ThemePreset.DefaultName;

		/// <summary>A felhasználó saját témája (null, amíg nem készített).</summary>
		public ThemePreset? CustomTheme { get; set; }

		[JsonConverter(typeof(JsonStringEnumConverter))]
		public StartupMode StartupMode { get; set; } = StartupMode.Off;

		/// <summary>Az X gomb nem kilép, hanem a tálcára (tray) küldi az appot.</summary>
		public bool CloseToTray { get; set; }

		/// <summary>A minimize gomb a tálcára (tray) küldi az appot a tálca gomb helyett.</summary>
		public bool MinimizeToTray { get; set; }

		/// <summary>Mi történjen az ablakkal a Play gomb után. Alapból a tálcára kerül (mint a régi kapcsoló bekapcsolt állapota).</summary>
		[JsonConverter(typeof(JsonStringEnumConverter))]
		public GamePlayWindowBehavior PlayWindowBehavior { get; set; } = GamePlayWindowBehavior.HideToTray;

		/// <summary>
		/// RÉGI kapcsoló (igen/nem). Csak a régi Settings.json beolvasásához maradt meg: a SettingsService
		/// átviszi a PlayWindowBehavior-ba, majd null-ra állítja, így az új fájlokba már nem íródik ki.
		/// </summary>
		[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
		public bool? HideToTrayOnPlay { get; set; }

		/// <summary>Melyik oldal nyíljon meg induláskor: Home / Library / Statistics.</summary>
		public string DefaultPage { get; set; } = "Home";

		/// <summary>Indításkor újraolvassa a launcherek (Steam, Epic, ...) könyvtárát.</summary>
		public bool ScanOnStartup { get; set; } = true;

		/// <summary>Háttérben ellenőrzi és letölti az új verziót (indításkor, majd 6 óránként).</summary>
		public bool AutoCheckForUpdates { get; set; } = true;

		/// <summary>Az első indításkori beállító ablak (téma, tray, Windows-indítás) már lement.</summary>
		public bool InitialSetupCompleted { get; set; }

		/// <summary>A "az app a tálcán fut tovább" buborék egyszer már megjelent.</summary>
		public bool TrayHintShown { get; set; }

		// ---------------- GAMING MODES ----------------

		/// <summary>Mi történjen a Play gombnál (a játékonkénti beállítás felülírhatja).</summary>
		[JsonConverter(typeof(JsonStringEnumConverter))]
		public LaunchBehavior GameModeBehavior { get; set; } = LaunchBehavior.Off;

		/// <summary>Az "induljon-e valami a játékkal" első indításkori kérdés már lement.</summary>
		public bool GameModeSetupCompleted { get; set; }

		/// <summary>A felhasználó által felvett egyéni appok (exe-k), amik a játékkal együtt indíthatók.</summary>
		public List<CustomGameModeApp> CustomGameModeApps { get; set; } = new();
	}
}
