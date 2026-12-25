using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Playnite.SDK.Models;

namespace KippixHelper
{
    /// <summary>
    /// Home settings › Background › ANIMATED ART › Animated covers: the highlighted cover zooms in and out very slowly (1.00 to
    /// 1.06 and back, about 14 s each way, the centre wandering). WPF animations on one transform (20 fps, no per-frame code),
    /// holding still while the home screen is covered, gone with Reduce motion or while saving battery.
    /// </summary>
    public partial class ThemeApi
    {
        private const double LivingRestSeconds = 1.0;   // the highlight rests this long before the card comes alive

        /// <summary>Reduce motion or battery saving: nothing living (the setting is kept).</summary>
        private bool LivingBlocked { get { return settings.ReduceMotion || batterySaving || LiveBatteryPause(); } }
        private bool LivingActive { get { return livingCard != null; } }

        // ---------------- the highlighted card ----------------

        private Grid livingCard;
        private FrameworkElement livingCardTile;
        private Guid livingCardGame = Guid.Empty;
        private DependencyPropertyChangedEventHandler livingCardOnContext;
        private readonly List<AnimationClock> livingCardClocks = new List<AnimationClock>();
        private int livingCardGen;
        private ScaleTransform livingCardZoom;
        private double livingCardW, livingCardH;
        private TimeSpan livingCardPlayed;   // how far the zoom had got when it last held still
        private readonly System.Diagnostics.Stopwatch livingCardSince = new System.Diagnostics.Stopwatch();   // runs while it moves

        /// <summary>From AnimArtTick (home screen visible): the highlighted card's slow zoom.</summary>
        private void LivingCardTick(FrameworkElement selTile, Game game, bool rested)
        {
            bool want = selTile != null && game != null && !LivingBlocked
                        && !(previewPlaying && settings.PreviewMode == 1);   // (a trailer preview playing in the card has it)
            if (!want)
            {
                if (livingCard != null) LivingCardHide(true);
                return;
            }
            if (livingCard != null && ReferenceEquals(livingCardTile, selTile) && livingCardGame == game.Id) return;
            if (!rested) { if (livingCard != null) LivingCardHide(true); return; }
            LivingCardHide(false);
            LivingCardShow(selTile, game);
        }

        private bool LivingCardShow(FrameworkElement tile, Game game)
        {
            Panel parent;
            int index;
            double corner;
            if (!CardMediaSpot(tile, true, out parent, out index, out corner)) return false;
            // the picture the card shows: the wide art, the cover, or the carousel's picture (an ImageBrush on a Border)
            FrameworkElement src = null;
            Binding source = null;
            if (parent.Name == "KX_WideArt") src = UiTools.FindByName(parent, "KX_WideImage") as Image;
            if (src == null) { var pick = UiTools.FindByName(tile, "KX_ShuffleCover") as Image; if (pick != null && pick.Source != null) src = pick; }   // (Shuffle covers' pick, when the card shows one)
            if (src == null) src = UiTools.FindByName(tile, "PART_ImageCover") as Image;
            if (src != null) { if (((Image)src).Source == null) return false; source = new Binding("Source") { Source = src }; }
            else
            {
                var b = parent.Children.Count > 1 ? parent.Children[1] as Border : null;
                var brush = b != null ? b.Background as ImageBrush : null;
                if (brush == null || brush.ImageSource == null) return false;
                src = b;
                source = new Binding("Background.ImageSource") { Source = b };
            }
            double w = src.ActualWidth, h = src.ActualHeight;
            if (w < 40 || h < 40) return false;

            var host = new Grid { ClipToBounds = true, IsHitTestVisible = false, Focusable = false, Opacity = 0 };
            Grid.SetRow(host, Grid.GetRow(src)); Grid.SetColumn(host, Grid.GetColumn(src));
            Grid.SetRowSpan(host, Grid.GetRowSpan(src)); Grid.SetColumnSpan(host, Grid.GetColumnSpan(src));
            if (corner > 0)
            {
                double c = corner;
                host.SizeChanged += (s, e) => host.Clip = new RectangleGeometry(new Rect(0, 0, host.ActualWidth, host.ActualHeight), c, c);
            }
            var img = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Fant);
            img.SetBinding(Image.SourceProperty, source);
            var zoom = new ScaleTransform(1, 1, w * 0.5, h * 0.5);
            img.RenderTransform = zoom;
            host.Children.Add(img);

            // (0.81: no sheen of light across it, only the zoom)

            try
            {
                parent.Children.Insert(Math.Max(0, Math.Min(parent.Children.Count, index)), host);
            }
            catch (Exception ex) { logger.Warn("Kippix: living picture (card): " + ex.Message); return false; }

            livingCard = host;
            livingCardTile = tile;
            livingCardGame = game.Id;
            livingCardZoom = zoom;
            livingCardW = w;
            livingCardH = h;
            livingCardPlayed = TimeSpan.Zero;
            livingCardOnContext = (s, e) => LivingCardHide(false);   // (the card handed to another game while scrolling)
            tile.DataContextChanged += livingCardOnContext;
            int gen = ++livingCardGen;

            if (!animPaused) LivingCardMove();

            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300));
            host.BeginAnimation(UIElement.OpacityProperty, fadeIn);
            return gen == livingCardGen;
        }

        /// <summary>The slow drift and zoom starts, or moves on from where it held still.</summary>
        private void LivingCardMove()
        {
            var zoom = livingCardZoom;
            if (livingCard == null || zoom == null || livingCardClocks.Count > 0) return;
            double w = livingCardW, h = livingCardH;
            var at = livingCardPlayed;
            // (the centre wanders, so it pans as it zooms; at 1.0 it matches the cover exactly)
            LivingRun(livingCardClocks, zoom, new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }, PingPong(1.0, 1.06, 14, at));
            LivingRun(livingCardClocks, zoom, new[] { ScaleTransform.CenterXProperty }, PingPong(w * 0.34, w * 0.66, 19, at));
            LivingRun(livingCardClocks, zoom, new[] { ScaleTransform.CenterYProperty }, PingPong(h * 0.38, h * 0.62, 23, at));
            livingCardSince.Restart();
        }

        /// <summary>
        /// The card can't be seen (the screensaver, the game page or a panel over it, Playnite not in front): the zoom holds where
        /// it is. A paused clock still has WPF draw at its frame rate, so the clocks go, and LivingCardMove starts new ones from
        /// the same point once the card is back.
        /// </summary>
        private void LivingCardHold()
        {
            if (livingCardClocks.Count == 0) return;
            var zoom = livingCardZoom;
            if (zoom != null)
            {
                // what the animation shows becomes the transform's own value, so the picture stays put without the clocks
                zoom.ScaleX = zoom.ScaleX;
                zoom.ScaleY = zoom.ScaleY;
                zoom.CenterX = zoom.CenterX;
                zoom.CenterY = zoom.CenterY;
            }
            livingCardPlayed += livingCardSince.Elapsed;
            livingCardSince.Reset();
            LivingStopClocks(livingCardClocks);
            livingCardClocks.Clear();
        }

        private void LivingCardHide(bool fade)
        {
            var host = livingCard;
            var tile = livingCardTile;
            livingCard = null;
            livingCardTile = null;
            livingCardZoom = null;
            livingCardGame = Guid.Empty;
            livingCardGen++;
            if (tile != null && livingCardOnContext != null) { try { tile.DataContextChanged -= livingCardOnContext; } catch (Exception) { } }
            livingCardOnContext = null;
            var clocks = new List<AnimationClock>(livingCardClocks);
            livingCardClocks.Clear();
            if (host == null) { LivingStopClocks(clocks); return; }
            Action gone = () =>
            {
                LivingStopClocks(clocks);
                try { var p = VisualTreeHelper.GetParent(host) as Panel; if (p != null) p.Children.Remove(host); } catch (Exception) { }
            };
            if (!fade || settings.ReduceMotion || host.Opacity <= 0.01) { gone(); return; }
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
            a.Completed += (s, e) => gone();
            host.BeginAnimation(UIElement.OpacityProperty, a);
        }

        /// <summary>The home screen is covered (or back): everything living holds still where it is.</summary>
        private void LivingPause(bool pause)
        {
            try { if (pause) LivingCardHold(); else LivingCardMove(); } catch (Exception) { }
        }

        /// <summary>Back to the plain cover (Animated covers off, Reduce motion, battery saving).</summary>
        private void LivingStop() { LivingCardHide(false); }

        /// <summary>Back and forth for ever (<paramref name="played"/>: started that far in).</summary>
        private static DoubleAnimation PingPong(double from, double to, double seconds, TimeSpan played = default(TimeSpan))
        {
            return new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, BeginTime = -played, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        }

        /// <summary>
        /// Starts an animation on a transform / element as a clock (kept, so it can be paused and stopped), at 20 fps: nothing
        /// here moves more than about 20 px a second, and every frame redraws the whole card or background.
        /// </summary>
        private static void LivingRun(List<AnimationClock> into, DependencyObject target, DependencyProperty[] props, AnimationTimeline a)
        {
            Timeline.SetDesiredFrameRate(a, 20);
            var clock = a.CreateClock();
            var an = target as IAnimatable;
            if (an == null) return;
            foreach (var p in props) an.ApplyAnimationClock(p, clock);
            into.Add(clock);
        }

        private static void LivingStopClocks(List<AnimationClock> clocks)
        {
            foreach (var c in clocks) { try { c.Controller.Stop(); c.Controller.Remove(); } catch (Exception) { } }
        }
    }
}
