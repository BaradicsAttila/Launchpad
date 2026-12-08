using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LaunchPad.Model;
using LaunchPad.View;
using Microsoft.Win32;

namespace LaunchPad.Services
{
	/// <summary>
	/// A "gaming modes": a játékkal együtt indítható appok (Spotify, YouTube, Discord, egyéni exe-k)
	/// és a "Steam előbb induljon el" logika. A GameLauncher hívja a Play gombnál.
	/// </summary>
	public sealed class GameModeService
	{
		public const string SpotifyId = "spotify";
		public const string YouTubeId = "youtube";
		public const string DiscordId = "discord";

		// Ennyit várunk legfeljebb, hogy a Steam elinduljon és bejelentkezzen. Utána a játék így is indul.
		private static readonly TimeSpan SteamTimeout = TimeSpan.FromSeconds(60);

		private readonly SettingsService _settings;

		public GameModeService(SettingsService settings)
		{
			_settings = settings;
		}

		// -------------------------------------------------------------------
		// BEÁLLÍTÁSOK / SEGÉDEK
		// -------------------------------------------------------------------

		/// <summary>A Settingsben beállított alapviselkedés (minden játékra, aminek nincs saját beállítása).</summary>
		public LaunchBehavior GlobalBehavior => _settings.Current.GameModeBehavior;

		/// <summary>A játék tényleges viselkedése: a saját beállítása, vagy ha nincs, az alapértelmezett.</summary>
		public LaunchBehavior GetEffectiveBehavior(Game game) => game.LaunchBehaviorOverride ?? GlobalBehavior;

		public static string Describe(LaunchBehavior behavior) => behavior switch
		{
			LaunchBehavior.Auto => "Start automatically",
			LaunchBehavior.Ask => "Ask me every time",
			_ => "Don't start anything",
		};

		/// <summary>Beépített + a felhasználó által felvett appok, ebben a sorrendben.</summary>
		public IReadOnlyList<GameModeTool> GetTools()
		{
			var list = new List<GameModeTool>
			{
				new(SpotifyId, "Spotify", GameModeToolKind.Protocol, "spotify:"),
				new(YouTubeId, "YouTube", GameModeToolKind.Url, "https://www.youtube.com"),
				new(DiscordId, "Discord", GameModeToolKind.Protocol, "discord://"),
			};

			foreach (var app in _settings.Current.CustomGameModeApps)
			{
				if (string.IsNullOrWhiteSpace(app.Id) || string.IsNullOrWhiteSpace(app.Path)) continue;
				list.Add(new GameModeTool(app.Id, app.Name, GameModeToolKind.Executable, app.Path, IsCustom: true));
			}

			return list;
		}

		/// <summary>Elmenti a popupban választottakat a játékhoz (appok + Steam-kapcsoló).</summary>
		public void ApplyChoice(Game game, IEnumerable<string> toolIds, bool startSteam)
		{
			game.GameModeIds = toolIds.Distinct().ToList();

			// Ha a választás megegyezik az automatikussal (Steam játéknál igen, másnál nem), nem tároljuk külön.
			bool automatic = string.Equals(game.Platform, "Steam", StringComparison.OrdinalIgnoreCase);
			game.StartSteamFirst = startSteam == automatic ? null : startSteam;
		}

		// -------------------------------------------------------------------
		// APPOK INDÍTÁSA
		// -------------------------------------------------------------------

		public void StartTools(IEnumerable<string> toolIds)
		{
			var all = GetTools().ToDictionary(t => t.Id);

			foreach (var id in toolIds.Distinct())
			{
				if (!all.TryGetValue(id, out var tool)) continue;

				try
				{
					StartTool(tool);
				}
				catch (Exception ex)
				{
					// Egy app hibája ne akadályozza a játék indítását.
					Debug.WriteLine($"[GameMode] {tool.Name} nem indítható: {ex.Message}");
				}
			}
		}

		private static void StartTool(GameModeTool tool)
		{
			switch (tool.Kind)
			{
				case GameModeToolKind.Protocol:
				case GameModeToolKind.Url:
					Process.Start(new ProcessStartInfo(tool.Target) { UseShellExecute = true })?.Dispose();
					break;

				case GameModeToolKind.Executable:
					if (!File.Exists(tool.Target) || IsExeRunning(tool.Target)) return;

					Process.Start(new ProcessStartInfo(tool.Target)
					{
						UseShellExecute = true,
						WorkingDirectory = Path.GetDirectoryName(tool.Target) ?? string.Empty,
					})?.Dispose();
					break;
			}
		}

		private static bool IsExeRunning(string exePath)
		{
			var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exePath));
			try { return processes.Length > 0; }
			finally { foreach (var p in processes) p.Dispose(); }
		}

		// -------------------------------------------------------------------
		// STEAM
		// -------------------------------------------------------------------

		private static bool IsSteamRunning()
		{
			var processes = Process.GetProcessesByName("steam");
			try { return processes.Length > 0; }
			finally { foreach (var p in processes) p.Dispose(); }
		}

		/// <summary>
		/// A Steam fut ÉS be van jelentkezve. A bejelentkezett felhasználó azonosítóját a Steam a registrybe írja
		/// (ActiveProcess\ActiveUser, kilépéskor 0). Ha ez nem olvasható, a futás is elég.
		/// </summary>
		private static bool IsSteamReady()
		{
			if (!IsSteamRunning()) return false;

			try
			{
				var value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam\ActiveProcess", "ActiveUser", null);
				return value is not int user || user != 0;
			}
			catch
			{
				return true;
			}
		}

		private static string? FindSteamExe()
		{
			string? Normalize(string? path)
			{
				if (string.IsNullOrWhiteSpace(path)) return null;
				try { return Path.GetFullPath(path); }
				catch { return null; }
			}

			try
			{
				var exe = Normalize(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamExe", null) as string);
				if (exe != null && File.Exists(exe)) return exe;

				var root = Normalize(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string);
				if (root != null)
				{
					var candidate = Path.Combine(root, "steam.exe");
					if (File.Exists(candidate)) return candidate;
				}
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[GameMode] Steam keresése: {ex.Message}");
			}

			const string fallback = @"C:\Program Files (x86)\Steam\steam.exe";
			return File.Exists(fallback) ? fallback : null;
		}

		/// <summary>
		/// Ha a Steam nem fut (a tray-ben sem), elindítja csendben (tray-be), és megvárja, amíg bejelentkezik.
		/// Ha nem található / nem indul el időben, nem akadályozza a játék indítását.
		/// A UI szálról hívandó (haladásjelző ablakot mutat).
		/// </summary>
		public async Task EnsureSteamRunningAsync()
		{
			if (IsSteamReady()) return;

			string? exe = null;
			if (!IsSteamRunning())
			{
				exe = FindSteamExe();
				if (exe == null) return;   // nincs Steam, a játék induljon így
			}

			var progress = new ScanProgressWindow();
			progress.SetTitle("Starting Steam");
			progress.Report("Waiting for Steam to be ready...");
			progress.Show();

			try
			{
				if (exe != null)
				{
					try
					{
						Process.Start(new ProcessStartInfo(exe)
						{
							UseShellExecute = true,
							Arguments = "-silent",   // csak a tray-ben nyílik meg, nem ugrik fel az ablaka
							WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty,
						})?.Dispose();
					}
					catch (Exception ex)
					{
						Debug.WriteLine($"[GameMode] A Steam nem indítható: {ex.Message}");
						return;
					}
				}

				var started = DateTime.UtcNow;
				while (DateTime.UtcNow - started < SteamTimeout)
				{
					if (IsSteamReady())
					{
						// Kis türelmi idő, hogy a kliens teljesen felálljon.
						await Task.Delay(1500);
						return;
					}

					await Task.Delay(500);
				}
			}
			finally
			{
				progress.Close();
			}
		}
	}
}
