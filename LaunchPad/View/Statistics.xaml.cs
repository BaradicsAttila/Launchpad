using System.ComponentModel;
using System.Windows.Controls;
using LaunchPad.ViewModel;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.View
{
	/// <summary>
	/// Interaction logic for Statistics.xaml
	/// </summary>
	public partial class Statistics : UserControl
	{
		public Statistics()
		{
			InitializeComponent();

			// A tervezőben (Visual Studio designer) nincs DI konténer.
			if (DesignerProperties.GetIsInDesignMode(this)) return;

			var viewModel = App.ServiceProvider.GetRequiredService<StatisticsViewModel>();
			DataContext = viewModel;

			// Amíg az oldal látszik, a futó játék sessionje élőben frissül; eltűnéskor az időzítő leáll.
			Loaded += (_, _) => viewModel.Start();
			Unloaded += (_, _) => viewModel.Stop();
		}
	}
}
