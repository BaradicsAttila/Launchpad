using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LaunchPad.Model;
using LaunchPad.Services;

namespace LaunchPad.View
{
	public enum GameModeWindowMode
	{
		/// <summary>Library 3 pontos menü: "Set gaming modes..." - a játék tartós beállításai.</summary>
		Edit,
		/// <summary>Play-nél, "Ask me" módban: egyszeri választás az indítás előtt.</summary>
		Launch
	}

	/// <summary>Egy pipálható app a listában.</summary>
	public sealed class ToolChoice
	{
		public GameModeTool Tool { get; }
		public string Name => Tool.Name;
		public bool IsChecked { get; set; }

		public ToolChoice(GameModeTool tool, bool isChecked)
		{
			Tool = tool;
			IsChecked = isChecked;
		}
	}

	/// <summary>
	/// Edit módban: a játék viselkedése (Default / Automatically / Ask / Don't start), a hozzá tartozó appok és a Steam-kapcsoló.
	/// Launch módban: ugyanez, de egyszeri választásként - a játék akkor indul, ha OK-t nyomtunk (Cancel = nem indul).
	/// </summary>
	public partial class GameModeWindow : Window
	{
		private readonly Game _game;
		private readonly GameModeWindowMode _mode;
		private readonly List<ToolChoice> _choices = new();

		/// <summary>Null = az alapértelmezett (Settings) viselkedés. Csak Edit módban van értelme.</summary>
		public LaunchBehavior? SelectedBehavior { get; private set; }

		public List<string> SelectedToolIds { get; private set; } = new();

		public bool StartSteam { get; private set; }

		/// <summary>Launch módban: a választás legyen a játék tartós beállítása is.</summary>
		public bool RememberChoice { get; private set; }

		public GameModeWindow(Game game, GameModeWindowMode mode, GameModeService modes, Window? owner)
		{
			InitializeComponent();

			_game = game;
			_mode = mode;

			if (owner != null)
			{
				Owner = owner;
				WindowStartupLocation = WindowStartupLocation.CenterOwner;
			}
			else
			{
				// Nincs látható főablak: középre kerül, és a tálcán is látszik, hogy ne vesszen el.
				WindowStartupLocation = WindowStartupLocation.CenterScreen;
				ShowInTaskbar = true;
			}

			MaxHeight = SystemParameters.WorkArea.Height - 20;

			// Appok: a játék alapbeállításai be vannak pipálva.
			var selected = new HashSet<string>(game.GameModeIds ?? new List<string>());
			foreach (var tool in modes.GetTools())
				_choices.Add(new ToolChoice(tool, selected.Contains(tool.Id)));
			ToolsList.ItemsSource = _choices;

			SteamToggle.IsChecked = game.ShouldStartSteam;

			if (mode == GameModeWindowMode.Edit)
			{
				TitleText.Text = "Gaming modes";
				SubtitleText.Text = game.Name;
				OkButton.Content = "Save";
				RememberSection.Visibility = Visibility.Collapsed;
				ToolsLabel.Text = "START WITH THIS GAME";

				var current = game.LaunchBehaviorOverride?.ToString() ?? "Default";
				var chip = BehaviorSection.Children.OfType<WrapPanel>().First().Children.OfType<RadioButton>()
					.FirstOrDefault(r => string.Equals(r.Tag as string, current, StringComparison.OrdinalIgnoreCase));
				if (chip != null) chip.IsChecked = true;

				BehaviorHint.Text = $"Default follows your Settings: {GameModeService.Describe(modes.GlobalBehavior).ToLowerInvariant()}. " +
									"The ticked apps start automatically, or come pre-ticked when you are asked.";
			}
			else
			{
				TitleText.Text = $"Launch {game.Name}";
				SubtitleText.Text = "Choose what should start along with the game.";
				OkButton.Content = "Launch";
				BehaviorSection.Visibility = Visibility.Collapsed;
				ToolsLabel.Text = "START WITH THIS GAME";
				RememberSection.Visibility = Visibility.Visible;
			}
		}

		private void Cancel_Click(object sender, RoutedEventArgs e)
		{
			DialogResult = false;
		}

		private void Ok_Click(object sender, RoutedEventArgs e)
		{
			if (_mode == GameModeWindowMode.Edit)
			{
				var chosen = BehaviorSection.Children.OfType<WrapPanel>().First().Children.OfType<RadioButton>()
					.FirstOrDefault(r => r.IsChecked == true);

				SelectedBehavior = (chosen?.Tag as string) switch
				{
					"Auto" => LaunchBehavior.Auto,
					"Ask" => LaunchBehavior.Ask,
					"Off" => LaunchBehavior.Off,
					_ => null,
				};
			}

			SelectedToolIds = _choices.Where(c => c.IsChecked).Select(c => c.Tool.Id).ToList();
			StartSteam = SteamToggle.IsChecked == true;
			RememberChoice = _mode == GameModeWindowMode.Launch && RememberToggle.IsChecked == true;

			DialogResult = true;
		}
	}
}
