using System;
using System.ComponentModel;
using System.Windows.Controls;
using LaunchPad.Helpers;
using LaunchPad.ViewModel;
using Microsoft.Extensions.DependencyInjection;

namespace LaunchPad.View
{
    /// <summary>
    /// Interaction logic for LeftMenu.xaml
    /// </summary>
    public partial class LeftMenu : UserControl
    {
        public LeftMenu()
        {
            InitializeComponent();

            // A kijelölés "átúszik" az új menüpontra (nem ugrik át azonnal).
            SlideIndicator.Attach(MenuHost, MenuThumb, new[] { RBHome, RBLibrary, RBPick, RBStatistics, RBMacros, RBSettings });

            // A menü DataContext-je a MainPageVM (a menüpontok kijelölése), ezért a "Quick Launch"
            // és a "Now Playing" panel saját VM-et kap, csak a két panel Border-jére állítva.
            // A tervezőben (Visual Studio designer) nincs DI konténer.
            if (DesignerProperties.GetIsInDesignMode(this)) return;

            var vm = App.ServiceProvider.GetRequiredService<NowPlayingViewModel>();
            QuickLaunchPanel.DataContext = vm;
            NowPlayingPanel.DataContext = vm;
        }
    }
}


