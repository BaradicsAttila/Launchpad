using LaunchPad.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace LaunchPad.View
{
	/// <summary>
	/// Interaction logic for Library.xaml
	/// </summary>
	public partial class Library : UserControl
	{
		public Library()
		{
			InitializeComponent();
			DataContext = App.ServiceProvider.GetRequiredService<LibraryViewModel>();

			// A nézet eltűnésekor a VM leáll (élő szűrés/rendezés kikapcsol).
			Unloaded += (_, _) => (DataContext as IDisposable)?.Dispose();
		}

		/// <summary>
		/// A 3 pontos gomb bal kattintásra is megnyitja a menüt (alapból a ContextMenu csak jobb kattintásra nyílna).
		/// </summary>
		private void MoreButton_Click(object sender, RoutedEventArgs e)
		{
			if (sender is not Button { ContextMenu: { } menu } button) return;

			menu.PlacementTarget = button;
			menu.Placement = PlacementMode.Bottom;
			// A menü jobb széle a gomb jobb széléhez igazodik.
			menu.HorizontalOffset = button.ActualWidth - menu.Width;
			menu.IsOpen = true;
		}
	}
}
