using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using LaunchPad.Model;

namespace LaunchPad.ViewModel
{
	/// <summary>Egy sor a Custom lista szerkesztőjében: a játék + hogy benne van-e a listában.</summary>
	public sealed class PoolGameRow : ObservableObject
	{
		private bool _isSelected;

		public Game Game { get; }

		public PoolGameRow(Game game)
		{
			Game = game;
		}

		public string Name => Game.Name;
		public ImageSource? Icon => Game.Icon;

		public string Caption =>
			$"{Game.Platform}  ·  {(Game.TotalPlaytimeSeconds > 0 ? Game.TotalPlaytimeFormatted : "Never played")}";

		public bool IsSelected
		{
			get => _isSelected;
			set => SetProperty(ref _isSelected, value);
		}
	}
}
