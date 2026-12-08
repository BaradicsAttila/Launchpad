using System;

namespace LaunchPad.Model
{
	/// <summary>Mi történjen, amikor a Play gombra nyomunk.</summary>
	public enum LaunchBehavior
	{
		/// <summary>Semmilyen kiegészítő app nem indul a játékkal.</summary>
		Off,
		/// <summary>A játékhoz beállított appok automatikusan elindulnak.</summary>
		Auto,
		/// <summary>Play-nél felugrik egy ablak, ahol kiválasztható, mi induljon (a játék alapbeállításai be vannak pipálva).</summary>
		Ask
	}

	public enum GameModeToolKind
	{
		/// <summary>Protokoll-link (pl. "spotify:") - a Windows megnyitja a telepített appot.</summary>
		Protocol,
		/// <summary>Weboldal az alapértelmezett böngészőben.</summary>
		Url,
		/// <summary>Egy tetszőleges exe (a felhasználó vette fel a Settingsben).</summary>
		Executable
	}

	/// <summary>Egy app, amit a játékkal együtt lehet indítani (beépített vagy egyéni).</summary>
	public sealed record GameModeTool(
		string Id,
		string Name,
		GameModeToolKind Kind,
		string Target,
		bool IsCustom = false);

	/// <summary>A felhasználó által a Settingsben felvett egyéni exe (ez kerül a Settings.json-ba).</summary>
	public sealed class CustomGameModeApp
	{
		public string Id { get; set; } = "custom:" + Guid.NewGuid().ToString("N");
		public string Name { get; set; } = string.Empty;
		public string Path { get; set; } = string.Empty;
	}
}
