using System.Windows.Controls;

namespace LaunchPad.View
{
	/// <summary>
	/// Téma-kártyák + "Customize colors..." gomb. A DataContext-je egy ThemePickerViewModel,
	/// amit a használó állít be (Settings oldal / első indításkori ablak).
	/// </summary>
	public partial class ThemePicker : UserControl
	{
		public ThemePicker()
		{
			InitializeComponent();
		}
	}
}
