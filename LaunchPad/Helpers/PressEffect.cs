using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LaunchPad.Helpers
{
	/// <summary>
	/// Globális "lenyomás" animáció: az app MINDEN gombja (Button, RadioButton, CheckBox, ToggleButton)
	/// kicsit összemegy, amíg lenyomod, és rugalmasan visszapattan, amikor elengeded.
	/// Egyetlen helyen van bekötve (App.OnStartup -> PressEffect.Register()), a stílusokat nem kell módosítani.
	/// Egy konkrét gombnál kikapcsolható: helpers:PressEffect.IsEnabled="False".
	/// </summary>
	public static class PressEffect
	{
		private static bool _registered;

		public static readonly DependencyProperty IsEnabledProperty =
			DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(PressEffect), new PropertyMetadata(true));

		public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);
		public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

		private static readonly DependencyProperty IsPressedProperty =
			DependencyProperty.RegisterAttached("IsPressedState", typeof(bool), typeof(PressEffect), new PropertyMetadata(false));

		public static void Register()
		{
			if (_registered) return;
			_registered = true;

			EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseLeftButtonDownEvent,
				new MouseButtonEventHandler(OnPress), true);
			EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.PreviewMouseLeftButtonUpEvent,
				new MouseButtonEventHandler(OnRelease), true);
			EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.MouseLeaveEvent,
				new MouseEventHandler(OnLeave), true);
			EventManager.RegisterClassHandler(typeof(ButtonBase), UIElement.LostMouseCaptureEvent,
				new MouseEventHandler(OnLeave), true);
		}

		private static bool CanAnimate(ButtonBase button)
		{
			if (!GetIsEnabled(button) || !button.IsEnabled) return false;
			if (button is RepeatButton) return false;                 // görgetősáv / csúszka sín
			if (button.TemplatedParent is ComboBox) return false;     // a ComboBox saját nyitógombja
			return true;
		}

		private static ScaleTransform? GetScale(FrameworkElement element)
		{
			if (element.RenderTransform is ScaleTransform existing && !existing.IsFrozen)
				return existing;

			// Ha a gombnak már van saját transzformációja, azt nem bántjuk.
			if (element.RenderTransform != null && !element.RenderTransform.Value.IsIdentity)
				return null;

			var scale = new ScaleTransform(1, 1);
			element.RenderTransformOrigin = new Point(0.5, 0.5);
			element.RenderTransform = scale;
			return scale;
		}

		private static void OnPress(object sender, MouseButtonEventArgs e)
		{
			if (sender is not ButtonBase button || !CanAnimate(button)) return;

			var scale = GetScale(button);
			if (scale == null) return;

			// Kb. 5 képpontnyit megy össze, a nagy gombok arányosan kevesebbet.
			double sx = Math.Clamp(1 - 5.0 / Math.Max(button.ActualWidth, 1), 0.9, 0.99);
			double sy = Math.Clamp(1 - 5.0 / Math.Max(button.ActualHeight, 1), 0.9, 0.99);

			button.SetValue(IsPressedProperty, true);

			var duration = TimeSpan.FromMilliseconds(90);
			var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
			scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(sx, duration) { EasingFunction = ease });
			scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(sy, duration) { EasingFunction = ease });
		}

		private static void OnRelease(object sender, MouseButtonEventArgs e) => Release(sender as ButtonBase);

		private static void OnLeave(object sender, MouseEventArgs e) => Release(sender as ButtonBase);

		private static void Release(ButtonBase? button)
		{
			if (button == null || !(bool)button.GetValue(IsPressedProperty)) return;
			button.SetValue(IsPressedProperty, false);

			if (button.RenderTransform is not ScaleTransform scale || scale.IsFrozen) return;

			// Rugalmas visszapattanás: kicsit túllő, aztán megáll 1-nél.
			var duration = TimeSpan.FromMilliseconds(260);
			var ease = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut };
			scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
			scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
		}
	}
}
