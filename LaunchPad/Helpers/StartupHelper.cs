using System;
using System.Diagnostics;
using LaunchPad.Model;
using Microsoft.Win32;

namespace LaunchPad.Helpers
{
	/// <summary>
	/// A "indulás a Windowsszal" kezelése a HKCU\...\Run kulcson keresztül (nem kell admin jog).
	/// A parancs a --autostart kapcsolót kapja, így az app tudja, hogy a Windows indította,
	/// nem a felhasználó - és csak ilyenkor indulhat csendben a tálcán.
	/// </summary>
	public static class StartupHelper
	{
		public const string AutostartArgument = "--autostart";

		private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
		private const string ValueName = "LaunchPad";

		/// <summary>Beállítja (vagy törli) a Run bejegyzést a megadott mód szerint.</summary>
		public static void Apply(StartupMode mode)
		{
			try
			{
				using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
					?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
				if (key == null) return;

				if (mode == StartupMode.Off)
				{
					key.DeleteValue(ValueName, throwOnMissingValue: false);
					return;
				}

				var exe = Environment.ProcessPath;
				if (string.IsNullOrEmpty(exe)) return;

				key.SetValue(ValueName, $"\"{exe}\" {AutostartArgument}");
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"[StartupHelper] {ex.Message}");
			}
		}
	}
}
