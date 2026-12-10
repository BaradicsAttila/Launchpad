
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LaunchPad.Model;

namespace LaunchPad.ViewModel
{
	/// <summary>
	/// Egy sor a Settings "Per-game behavior" listájában: a játék neve + 4 chip (Default / Automatic / Ask / None).
	/// A választás közvetlenül a Game.LaunchBehaviorOverride-ba kerül (a GameService magától menti).
	/// </summary>
	public sealed class GameBehaviorRow : ObservableObject
	{
		public Game Game { get; }

		public GameBehaviorRow(Game game)
		{
			Game = game;
		}

		public string Name => Game.Name;
		public ImageSource? Icon => Game.Icon;

		public bool IsDefault
		{
			get => Game.LaunchBehaviorOverride == null;
			set { if (value) Set(null); }
		}

		public bool IsAuto
		{
			get => Game.LaunchBehaviorOverride == LaunchBehavior.Auto;
			set { if (value) Set(LaunchBehavior.Auto); }
		}

		public bool IsAsk
		{
			get => Game.LaunchBehaviorOverride == LaunchBehavior.Ask;
			set { if (value) Set(LaunchBehavior.Ask); }
		}

		public bool IsOff
		{
			get => Game.LaunchBehaviorOverride == LaunchBehavior.Off;
			set { if (value) Set(LaunchBehavior.Off); }
		}

		/// <summary>Újraolvastatja a chipeket (pl. miután a "Set gaming modes" ablak átállította a játékot).</summary>
		public void Refresh()
		{
			OnPropertyChanged(nameof(IsDefault));
			OnPropertyChanged(nameof(IsAuto));
			OnPropertyChanged(nameof(IsAsk));
			OnPropertyChanged(nameof(IsOff));
		}

		private void Set(LaunchBehavior? behavior)
		{
			if (Game.LaunchBehaviorOverride == behavior) return;

			Game.LaunchBehaviorOverride = behavior;

			OnPropertyChanged(nameof(IsDefault));
			OnPropertyChanged(nameof(IsAuto));
			OnPropertyChanged(nameof(IsAsk));
			OnPropertyChanged(nameof(IsOff));
		}
	}
}

