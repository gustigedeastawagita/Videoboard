
using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace Videoboard
{
    public partial class SplashWindow : Window
    {
        public SplashWindow()
        {
            InitializeComponent();
            Opacity = 0;
        }

        private void SplashWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // Fade in
            var fadeIn = new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(450)
            };

            BeginAnimation(Window.OpacityProperty, fadeIn);

            // Loading animation
            AnimateDot(Dot1, 0);
            AnimateDot(Dot2, 0.2);
            AnimateDot(Dot3, 0.4);
        }

        private void AnimateDot(UIElement dot, double delay)
        {
            var animation = new DoubleAnimation
            {
                From = 0.3,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(450),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromSeconds(delay)
            };

            dot.BeginAnimation(UIElement.OpacityProperty, animation);
        }
    }
}
