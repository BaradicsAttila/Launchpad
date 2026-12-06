
using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LaunchPad.Helpers
{
	public static class IconHelper
	{
		private static readonly Guid IID_ShellItemImageFactory =
			new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

		[ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),
		 InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		private interface IShellItemImageFactory
		{
			[PreserveSig]
			int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct SIZE
		{
			public int cx, cy;
			public SIZE(int x, int y) { cx = x; cy = y; }
		}

		[Flags]
		private enum SIIGBF
		{
			ResizeToFit = 0x00,
			BiggerSizeOk = 0x01,
			IconOnly = 0x04,
		}

		[DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
		private static extern void SHCreateItemFromParsingName(
			string path, IntPtr pbc, ref Guid riid, out IShellItemImageFactory factory);

		[DllImport("gdi32.dll")]
		private static extern bool DeleteObject(IntPtr hObject);

		[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern uint ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, uint count);

		/// <summary>Az exe-ben van-e beágyazott ikon (az index -1 = az ikonok számát adja vissza).</summary>
		private static bool HasEmbeddedIcon(string exePath)
		{
			try { return ExtractIconEx(exePath, -1, null, null, 0) > 0; }
			catch { return true; }   // ha nem tudjuk eldönteni, ne tiltsuk le az ikont
		}

		/// <summary>Színes lekerekített négyzet a játék kezdőbetűjével (ha az exének nincs ikonja).</summary>
		public static ImageSource CreatePlaceholder(string? name, int size = 128)
		{
			string letter = string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[..1].ToUpperInvariant();

			var visual = new DrawingVisual();
			using (var dc = visual.RenderOpen())
			{
				dc.DrawRoundedRectangle(
					new SolidColorBrush(Color.FromRgb(0x5A, 0x3B, 0xB2)),
					null,
					new Rect(0, 0, size, size),
					size * 0.2, size * 0.2);

				var text = new FormattedText(
					letter,
					CultureInfo.CurrentCulture,
					FlowDirection.LeftToRight,
					new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
					size * 0.55,
					Brushes.White,
					1.0);

				dc.DrawText(text, new Point((size - text.Width) / 2, (size - text.Height) / 2));
			}

			var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
			bitmap.Render(visual);
			bitmap.Freeze();
			return bitmap;
		}

		public static ImageSource? GetIcon(string? exePath, int size = 128)
		{
			if (string.IsNullOrEmpty(exePath)) return null;

			// Perjelek -> backslash, relatív részek feloldása
			try { exePath = Path.GetFullPath(exePath); }
			catch { return null; }

			if (!File.Exists(exePath)) return null;

			// Ha az exe-ben nincs beágyazott ikon, a shell csak az általános Windows-ikont adná:
			// inkább null, hogy a hívó (Game.Icon) a saját placeholder-ikont használhassa.
			if (string.Equals(Path.GetExtension(exePath), ".exe", StringComparison.OrdinalIgnoreCase)
				&& !HasEmbeddedIcon(exePath))
			{
				LogIconProblem(exePath, "no embedded icon (ExtractIconEx returned 0)");
				return null;
			}

			// 1) Shell (nagy felbontású) ikon. Egyes (régi, alfa nélküli) ikonoknál a shell olyan bitmapet ad,
			//    amiben minden pixel átlátszó - az "betöltődik", de üresnek látszik. Ezt kiszűrjük.
			var shell = GetShellIcon(exePath, size);
			if (shell != null && !IsFullyTransparent(shell)) return shell;
			LogIconProblem(exePath, shell == null ? "shell icon failed" : "shell icon is fully transparent");

			// 2) Tartalék: a klasszikus HICON alapú kiolvasás (ez a maszkot is helyesen kezeli).
			var legacy = GetLegacyIcon(exePath);
			if (legacy != null && !IsFullyTransparent(legacy)) return legacy;
			LogIconProblem(exePath, legacy == null ? "legacy icon failed" : "legacy icon is fully transparent");

			return null;
		}

		/// <summary>Igaz, ha a kép minden pixele teljesen átlátszó (azaz üresnek látszana).</summary>
		private static bool IsFullyTransparent(ImageSource image)
		{
			if (image is not BitmapSource source) return false;

			try
			{
				var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
				int stride = converted.PixelWidth * 4;
				var pixels = new byte[stride * converted.PixelHeight];
				converted.CopyPixels(pixels, stride, 0);

				for (int i = 3; i < pixels.Length; i += 4)
					if (pixels[i] != 0) return false;

				return true;
			}
			catch
			{
				return false;   // ha nem tudjuk ellenőrizni, ne dobjuk el
			}
		}

		/// <summary>Diagnosztika: ha egy exe ikonja nem tölthető be, a %AppData%\LaunchPad\icon.log-ba kerül.</summary>
		private static void LogIconProblem(string exePath, string reason)
		{
			System.Diagnostics.Debug.WriteLine($"[IconHelper] {reason}: {exePath}");
			try
			{
				var folder = Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
					"LaunchPad");
				Directory.CreateDirectory(folder);
				File.AppendAllText(
					Path.Combine(folder, "icon.log"),
					$"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {reason}: {exePath}{Environment.NewLine}");
			}
			catch { }
		}

		/// <summary>
		/// Kézzel választott ikon betöltése: kép (png/jpg/ico/bmp) vagy exe (abból kiolvassa az ikont).
		/// Null, ha a fájl nincs meg vagy nem használható.
		/// </summary>
		public static ImageSource? GetCustomIcon(string? path, int size = 128)
		{
			if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;

			try
			{
				if (string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
					return GetIcon(path, size);

				var bitmap = new BitmapImage();
				bitmap.BeginInit();
				bitmap.CacheOption = BitmapCacheOption.OnLoad;   // nem zárolja a fájlt
				bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
				bitmap.DecodePixelWidth = 256;
				bitmap.UriSource = new Uri(path);
				bitmap.EndInit();
				bitmap.Freeze();
				return bitmap;
			}
			catch { return null; }
		}

		private static ImageSource? GetShellIcon(string exePath, int size)
		{
			IntPtr hBitmap = IntPtr.Zero;
			IShellItemImageFactory? factory = null;
			try
			{
				var iid = IID_ShellItemImageFactory;
				SHCreateItemFromParsingName(exePath, IntPtr.Zero, ref iid, out factory);

				int hr = factory.GetImage(new SIZE(size, size),
										  SIIGBF.IconOnly | SIIGBF.BiggerSizeOk,
										  out hBitmap);
				if (hr != 0 || hBitmap == IntPtr.Zero)
				{
					System.Diagnostics.Debug.WriteLine($"[IconHelper] GetImage hiba 0x{hr:X8}: {exePath}");
					return null;
				}

				var source = Imaging.CreateBitmapSourceFromHBitmap(
					hBitmap, IntPtr.Zero, Int32Rect.Empty,
					BitmapSizeOptions.FromEmptyOptions());
				source.Freeze();
				return source;
			}
			catch (Exception ex)
			{
				System.Diagnostics.Debug.WriteLine($"[IconHelper] Shell hiba: {exePath} | {ex.Message}");
				return null;
			}
			finally
			{
				if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
				if (factory != null) Marshal.ReleaseComObject(factory);
			}
		}

		// Fallback: a régi 32x32-es módszer, még mindig jobb, mint a semmi
		private static ImageSource? GetLegacyIcon(string exePath)
		{
			try
			{
				using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
				if (icon == null) return null;

				var source = Imaging.CreateBitmapSourceFromHIcon(
					icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				source.Freeze();
				return source;
			}
			catch { return null; }
		}
	}
}
