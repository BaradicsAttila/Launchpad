using System;
using LaunchPad.Model;

namespace LaunchPad.Helpers
{
	/// <summary>
	/// A "What to play?" oldal készleteinek (pool) közös szabályai. A PickGameView és a Custom lista
	/// szerkesztője (PickPoolEditorWindow) is ezt használja, így a "Recently played" stb. mindenhol ugyanazt jelenti.
	/// </summary>
	public static class PickPools
	{
		/// <summary>"Recently played": ennyi napon belül játszott játékok.</summary>
		public const int RecentDays = 7;

		/// <summary>"Not played lately": ennél régebben (vagy sosem) játszott játékok.</summary>
		public const int LatelyDays = 30;

		/// <summary>Csak az elindítható, könyvtárban látszó játék kerülhet a készletbe.</summary>
		public static bool IsPlayable(Game game) => !game.IsExcluded && !game.IsDeleted;

		public static bool IsFavourite(Game game) => game.IsFavourite;

		public static bool IsRecent(Game game)
		{
			var last = game.LastPlayedUtc;
			return last.HasValue && last.Value >= DateTime.UtcNow.AddDays(-RecentDays);
		}

		public static bool IsNever(Game game) => game.TotalPlaytimeSeconds == 0;

		public static bool IsNotLately(Game game)
		{
			var last = game.LastPlayedUtc;
			return !last.HasValue || last.Value < DateTime.UtcNow.AddDays(-LatelyDays);
		}

		/// <summary>A Custom listában a játék azonosítója: a normalizált exe útvonal.</summary>
		public static string KeyOf(Game game) =>
			PathHelper.NormalizeFile(game.Source) ?? game.Source ?? string.Empty;
	}
}
