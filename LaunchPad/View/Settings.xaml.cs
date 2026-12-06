using System.ComponentModel;
using System.Windows.Controls;
using LaunchPad.ViewModel;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.View
{
	/// <summary>
	/// Interaction logic for Settings.xaml
	/// </summary>
	public partial class Settings : UserControl
	{
		public Settings()
		{
			InitializeComponent();

			// A tervezőben (Visual Studio designer) nincs DI konténer.
			if (DesignerProperties.GetIsInDesignMode(this)) return;

			DataContext = App.ServiceProvider.GetRequiredService<SettingsViewModel>();
		}
	}
}
