using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace KippixOverlay
{
    /// <summary>
    /// (1.2.0, issue #78) The overlay's second look, Bottom bar: it comes up from the bottom of the screen instead of sliding in
    /// from the left, the width of the screen, with the game still in view above it. The Home and Party tabs are tiles side by
    /// side (Left / Right along them); every page with sliders, options or a lot to read is the same list as the side panel's,
    /// in the middle of the bar. The pages themselves (what's on them, what each does) are shared: only how they're drawn is here.
    /// </summary>
    internal partial class OverlayWindow
    {
        private const double DockTilesHeight = 336, DockListHeight = 520, DockGlow = 24;
        private const double TileW = 176, TileH = 204, WideTileW = 560;

        private bool docked;   // the look this window is drawn in (Plugin settings › Look › Opens from)
        private bool tiled;    // the page on screen is tiles

        /// <summary>Where the window goes on the game's screen: only as big as what it draws (a see-through window is redrawn
        /// whole, by the processor, whenever something in it moves).</summary>
        private void PlaceWindow()
        {
            docked = plugin.Config.Look == 1;
            if (docked)
            {
                Width = dimBounds.Width;
                Height = Math.Min(DockListHeight + DockGlow, dimBounds.Height * 0.72);
                Left = dimBounds.Left;
                Top = dimBounds.Bottom - Height;
            }
            else
            {
                Width = PanelWidth + 40;
                Height = dimBounds.Height;
                Left = dimBounds.Left;
                Top = dimBounds.Top;
            }
        }

        private void BuildDockChrome()
        {
            panelShift = new TranslateTransform(0, 60);
            panel = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Height = Math.Min(DockTilesHeight, Height - DockGlow), RenderTransform = panelShift, Opacity = 0 };
            root.Children.Add(panel);
            panel.Children.Add(new Border { Background = theme.Panel, CornerRadius = new CornerRadius(30, 30, 0, 0) });
            // the glowing edge along the top, fading out before the corners
            var line = new Rectangle { Height = 4, RadiusX = 2, RadiusY = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(60, 0, 60, 0), Fill = theme.Gradient, Effect = theme.Glow(0.9) };
            var ends = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            ends.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            ends.GradientStops.Add(new GradientStop(Colors.Black, 0.18));
            ends.GradientStops.Add(new GradientStop(Colors.Black, 0.82));
            ends.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            ends.Freeze();
            line.OpacityMask = ends;
            panel.Children.Add(line);

            var dock = new DockPanel { Margin = new Thickness(56, 22, 56, 18), LastChildFill = true };
            panel.Children.Add(dock);

            // one line along the top: the tabs, the page's name (with its way back), then what's going on and the clock
            var top = new Grid { Margin = new Thickness(0, 0, 0, 12), MinHeight = 52 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tabStrip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            top.Children.Add(tabStrip);

            var hdr = new DockPanel { LastChildFill = true };
            var arrow = new TextBlock { Text = "\uE72B", FontFamily = IconFont, FontSize = 18, Foreground = OverlayTheme.TextSub, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(arrow, Dock.Left);
            hdr.Children.Add(arrow);
            pageTitle = new TextBlock { FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = OverlayTheme.TextMain, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            hdr.Children.Add(pageTitle);
            pageHeader = new Border { Child = hdr, Margin = new Thickness(28, 0, 20, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
            pageHeader.MouseLeftButtonUp += (s, e) => Back();
            Grid.SetColumn(pageHeader, 1);
            top.Children.Add(pageHeader);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            footer = new StackPanel { Orientation = Orientation.Horizontal, Focusable = false, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
            sessionItem = BarItem("\uE916", out sessionText);
            footer.Children.Add(sessionItem);
            audioItem = BarItem("\uE767", out audioText);
            audioText.MaxWidth = 260;
            footer.Children.Add(audioItem);
            discordItem = BarItem(DiscordGlyph, out discordText);
            footer.Children.Add(discordItem);
            batteryItem = BarItem("\uE7FC", out statusText);
            footer.Children.Add(batteryItem);
            right.Children.Add(footer);
            clockText = new TextBlock { FontSize = 30, FontWeight = FontWeights.SemiBold, Foreground = OverlayTheme.TextMain, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(26, 0, 0, 0) };
            right.Children.Add(clockText);
            Grid.SetColumn(right, 2);
            top.Children.Add(right);
            DockPanel.SetDock(top, Dock.Top);
            dock.Children.Add(top);

            list = new StackPanel();
            scroller = new ScrollViewer { Content = list, Focusable = false };
            scroller.PreviewMouseWheel += (s, e) => { if (tiled) { scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta); e.Handled = true; } };
            dock.Children.Add(scroller);
        }

        /// <summary>Tiles for a tab's first page of things to press; a list for everything with options to change or text to read.</summary>
        private bool TilesFor(List<MenuEntry> page)
        {
            return docked && stack.Count == 1 && (tab == 0 || tab == 1) && !page.Exists(e => e.Kind == EntryKind.Text || e.Adjust != null);
        }

        /// <summary>The bar and its scrolling for the page about to show.</summary>
        private void DockLayout(bool tiles)
        {
            tiled = tiles;
            if (!docked) return;
            panel.Height = Math.Min(tiles ? DockTilesHeight : DockListHeight, Height - DockGlow);
            scroller.VerticalScrollBarVisibility = tiles ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
            scroller.HorizontalScrollBarVisibility = tiles ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
            list.Orientation = tiles ? Orientation.Horizontal : Orientation.Vertical;
            list.Width = tiles ? double.NaN : Math.Min(1040, Math.Max(480, Width - 140));
            list.HorizontalAlignment = tiles ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            // (room round the ends for a highlighted tile's glow)
            list.Margin = tiles ? new Thickness(14, 0, 14, 0) : new Thickness(0, 4, 0, 12);
        }

        /// <summary>The entries as tiles, in groups: a heading starts a new one under its name, a divider one without.</summary>
        private void RenderTiles()
        {
            StackPanel group = null;
            string name = null;
            foreach (MenuEntry e in entries)
            {
                if (e.Kind == EntryKind.Header || e.Kind == EntryKind.Divider) { name = e.Kind == EntryKind.Header ? e.Title : name; group = null; continue; }
                if (group == null)
                {
                    var column = new StackPanel { Margin = new Thickness(list.Children.Count == 0 ? 0 : 22, 0, 0, 0) };
                    column.Children.Add(new TextBlock { Text = (name ?? "").ToUpperInvariant(), FontSize = 14, FontWeight = FontWeights.Bold, Foreground = OverlayTheme.TextSub, Height = 22, Margin = new Thickness(6, 0, 0, 4) });
                    group = new StackPanel { Orientation = Orientation.Horizontal };
                    column.Children.Add(group);
                    list.Children.Add(column);
                    name = null;
                }
                group.Children.Add(BuildTile(e));
            }
        }

        private Border BuildTile(MenuEntry e)
        {
            bool wide = e.Kind == EntryKind.Card;
            bool cover = !string.IsNullOrEmpty(e.Image);
            var inside = new Grid();

            // ---- its words (the same parts as a row's, so they're kept up to date the same way)
            var text = new StackPanel { VerticalAlignment = wide ? VerticalAlignment.Center : VerticalAlignment.Bottom };
            if (!string.IsNullOrEmpty(e.Label))
                text.Children.Add(new TextBlock { Text = e.Label.ToUpperInvariant(), FontSize = 13, FontWeight = FontWeights.Bold, Foreground = theme.Accent, TextTrimming = TextTrimming.CharacterEllipsis });
            var titleRow = new DockPanel { LastChildFill = true };
            if (e.Dot != null)
            {
                e.DotVisual = new Ellipse { Width = 10, Height = 10, Fill = OverlayTheme.GoodBrush, Margin = new Thickness(8, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = e.Dot() ? Visibility.Visible : Visibility.Collapsed };
                DockPanel.SetDock(e.DotVisual, Dock.Right);
                titleRow.Children.Add(e.DotVisual);
            }
            e.TitleText = new TextBlock
            {
                Text = e.TitleFunc != null ? e.TitleFunc() : e.Title ?? "",
                FontSize = wide ? 24 : 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = e.Danger ? OverlayTheme.DangerBrush : OverlayTheme.TextMain,
                Opacity = e.Dim ? 0.65 : 1,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = wide ? (cover ? 33 : 66) : cover ? 26 : 50
            };
            titleRow.Children.Add(e.TitleText);
            text.Children.Add(titleRow);
            string sub = e.Sub != null ? e.Sub() : null;
            e.SubText = new TextBlock
            {
                Text = sub ?? "",
                FontSize = wide ? 16 : 14,
                Foreground = OverlayTheme.TextSub,
                Margin = new Thickness(0, 2, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = wide ? 44 : cover ? 20 : 40,
                Visibility = string.IsNullOrEmpty(sub) ? Visibility.Collapsed : Visibility.Visible
            };
            text.Children.Add(e.SubText);
            if (e.Extra != null) text.Children.Add(e.Extra);

            // ---- its picture or icon
            if (cover)
            {
                double w = wide ? 124 : TileW - 28, h = wide ? 166 : 108;
                var img = new Image { Width = w, Height = h, Stretch = Stretch.UniformToFill, Opacity = e.Dim ? 0.45 : 1, Source = LoadImage(e.Image, (int)(w * 2)), Clip = new RectangleGeometry(new Rect(0, 0, w, h), 10, 10) };
                if (wide)
                {
                    inside.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    inside.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    img.Margin = new Thickness(0, 0, 18, 0);
                    Grid.SetColumn(text, 1);
                }
                else img.VerticalAlignment = VerticalAlignment.Top;
                inside.Children.Add(img);
            }
            else if (e.Glyph != null || e.GlyphFunc != null)
            {
                e.GlyphText = new TextBlock
                {
                    FontFamily = IconFont, FontSize = 34, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Foreground = e.Danger ? OverlayTheme.DangerBrush : OverlayTheme.TextMain, Opacity = e.Dim ? 0.55 : 1, Margin = new Thickness(2, 4, 0, 0)
                };
                SetGlyph(e.GlyphText, e.GlyphFunc != null ? e.GlyphFunc() : e.Glyph);
                inside.Children.Add(e.GlyphText);
            }
            inside.Children.Add(text);

            if (e.Badge != null)
            {
                e.BadgeText = new TextBlock { FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                e.BadgeVisual = new Border { MinWidth = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = OverlayTheme.BadgeBrush, Padding = new Thickness(7, 0, 7, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = e.BadgeText };
                UpdateBadge(e);
                inside.Children.Add(e.BadgeVisual);
            }
            else if (e.Right != null)
            {
                var corner = new Border { Child = e.Right, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
                if (wide && cover) Grid.SetColumn(corner, 1);
                inside.Children.Add(corner);
            }

            var tile = new Border
            {
                Width = wide ? WideTileW : TileW,
                Height = TileH,
                CornerRadius = new CornerRadius(20),
                Padding = new Thickness(12),
                Margin = new Thickness(5, 0, 5, 0),
                Background = OverlayTheme.CardBg,
                BorderThickness = new Thickness(2.5),
                BorderBrush = Brushes.Transparent,
                Child = inside,
                Cursor = e.Selectable ? Cursors.Hand : Cursors.Arrow
            };
            e.Visual = tile;
            if (e.Selectable)
            {
                tile.MouseEnter += (s, a) => { if (mouseMoved) Select(entries.IndexOf(e)); };
                tile.MouseLeftButtonUp += (s, a) => { Select(entries.IndexOf(e)); ActivateSelected(); };
            }
            return tile;
        }

        /// <summary>The highlighted tile in view, with a little of the next one showing.</summary>
        private void ShowTile(int index, bool first, bool last)
        {
            if (first) scroller.ScrollToLeftEnd();
            else if (last) scroller.ScrollToRightEnd();
            else
            {
                var v = entries[index].Visual;
                v.BringIntoView(new Rect(-70, 0, v.Width + 140, v.Height));
            }
        }

        /// <summary>One press of the D-pad, stick or arrows: along the tiles, or up and down the list with Left / Right changing a value.</summary>
        private void Direction(int x, int y)
        {
            if (tiled) { if (x != 0) Move(x); return; }
            if (y != 0) Move(y);
            if (x != 0) AdjustSelected(x);
        }
    }
}
