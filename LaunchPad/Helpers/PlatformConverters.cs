using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace LaunchPad.Helpers
{
	/// <summary>Platform neve -> a kis platform-jelvény háttérszíne.</summary>
	public sealed class PlatformBrushConverter : IValueConverter
	{
		private static readonly Dictionary<string, Brush> Map = new(StringComparer.OrdinalIgnoreCase)
		{
			["Steam"] = Make("#1B2838"),
			["Epic"] = Make("#3A3A3A"),
			["Ubisoft"] = Make("#0070FF"),
			["EA"] = Make("#E5322D"),
			["GOG"] = Make("#86328A"),
			["Battle.net"] = Make("#148EFF"),
		};

		private static readonly Brush Fallback = Make("#5A3BB2");

		private static Brush Make(string hex)
		{
			var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
			brush.Freeze();
			return brush;
		}

		public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
			value is string name && Map.TryGetValue(name, out var brush) ? brush : Fallback;

		public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
			throw new NotSupportedException();
	}

	/// <summary>
	/// Platform neve -> a jelvényben látszó monogram. Ha később valódi logókat teszel be
	/// (PNG/SVG), ezt a konvertert kell lecserélni egy ImageSource-t visszaadóra.
	/// </summary>
	public sealed class PlatformGlyphConverter : IValueConverter
	{
		public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
			(value as string) switch
			{
				"Steam" => "S",
				"Epic" => "E",
				"Ubisoft" => "U",
				"EA" => "EA",
				"GOG" => "G",
				"Battle.net" => "B",
				_ => "•",
			};

		public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
			throw new NotSupportedException();
	}
}
