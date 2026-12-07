using LaunchPad.ViewModel;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LaunchPad.View
{
    /// <summary>
    /// Interaction logic for HomeView.xaml
    /// A kedvencek egysoros, lapozható sorban jelennek meg. A nyilak animáltan görgetnek,
    /// a bal nyíl csak akkor látszik, ha nem az elején vagyunk, a jobb csak ha nem a végén.
    /// </summary>
    public partial class HomeView : UserControl
    {
        // Egy kártya szélessége (230) + a jobb oldali margó (14).
        private const double CardStep = 244;
        private const double AnimationMs = 280;

        private bool _animating;
        private double _animFrom;
        private double _animTo;
        private DateTime _animStart;

        public HomeView()
        {
            InitializeComponent();
            DataContext = App.ServiceProvider.GetRequiredService<HomeViewModel>();

            // A nézet eltűnésekor a VM leiratkozik a játék-eseményekről, az animáció leáll.
            Unloaded += (_, _) =>
            {
                StopAnimation();
                (DataContext as IDisposable)?.Dispose();
            };
        }

        // -------------------------------------------------------------------
        // NYILAK LÁTHATÓSÁGA
        // -------------------------------------------------------------------

        private void FavScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            UpdateArrows();
        }

        private void UpdateArrows()
        {
            double offset = FavScroll.HorizontalOffset;
            double max = FavScroll.ScrollableWidth;

            LeftArrow.Visibility = offset > 1 ? Visibility.Visible : Visibility.Collapsed;
            RightArrow.Visibility = offset < max - 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        // -------------------------------------------------------------------
        // LAPOZÁS
        // -------------------------------------------------------------------

        /// <summary>Ahová a görgetés tart (animáció közben a célpont, különben a mostani pozíció).</summary>
        private double CurrentTarget => _animating ? _animTo : FavScroll.HorizontalOffset;

        /// <summary>Egy lapozás: annyi kártya, amennyi most kifér (legalább egy).</summary>
        private double PageStep()
        {
            int visible = (int)Math.Floor(FavScroll.ViewportWidth / CardStep);
            return Math.Max(1, visible) * CardStep;
        }

        private void LeftArrow_Click(object sender, RoutedEventArgs e) => AnimateTo(CurrentTarget - PageStep());

        private void RightArrow_Click(object sender, RoutedEventArgs e) => AnimateTo(CurrentTarget + PageStep());

        // Egérgörgő: vízszintesen görgeti a sort.
        private void FavScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (FavScroll.ScrollableWidth <= 0) return;

            AnimateTo(CurrentTarget - e.Delta);
            e.Handled = true;
        }

        // Ha a felhasználó a görgetősávot fogja meg, az animáció ne harcoljon vele.
        private void FavScroll_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            StopAnimation();
        }

        // -------------------------------------------------------------------
        // SIMA GÖRGETÉS (ease-out animáció)
        // -------------------------------------------------------------------

        private void AnimateTo(double target)
        {
            _animFrom = FavScroll.HorizontalOffset;
            _animTo = Math.Clamp(target, 0, FavScroll.ScrollableWidth);
            _animStart = DateTime.UtcNow;

            if (!_animating)
            {
                _animating = true;
                CompositionTarget.Rendering += OnRendering;
            }
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            double t = (DateTime.UtcNow - _animStart).TotalMilliseconds / AnimationMs;

            if (t >= 1)
            {
                FavScroll.ScrollToHorizontalOffset(_animTo);
                StopAnimation();
                return;
            }

            double eased = 1 - Math.Pow(1 - t, 3);
            FavScroll.ScrollToHorizontalOffset(_animFrom + (_animTo - _animFrom) * eased);
        }

        private void StopAnimation()
        {
            if (!_animating) return;

            _animating = false;
            CompositionTarget.Rendering -= OnRendering;
        }
    }
}
