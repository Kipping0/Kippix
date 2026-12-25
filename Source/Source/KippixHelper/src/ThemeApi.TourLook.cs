using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace KippixHelper
{
    /// <summary>
    /// (0.97) Getting started › Pick a starting look. The layouts (Row, Grid, List, Board, Manual board, Folder); A on one picks it
    /// and shows its rows: Row's type (Lower, Tall, Full Screen), then its presets (Default and Kippix's designs). The highlight on
    /// any of them shows its picture (0.98: photos that come with the theme, Images\Welcome\Looks\&lt;slot&gt;_&lt;preset&gt;.jpg;
    /// one without a photo shows its drawing). Nothing changes behind until one is picked.
    /// </summary>
    public partial class ThemeApi
    {
        private string tourLookOpen;              // the layout whose type / preset rows show (null: all the layouts)
        private int tourCommitMode = -1, tourCommitDesign;
        private readonly Dictionary<string, string> tourPresetWas = new Dictionary<string, string>();   // slot → its preset before a preview
        private ImageSource tourSnapshot;
        private static int TourLookMode(string key)
        {
            switch (key) { case "grid": return 1; case "list": return 2; case "board": return 3; case "manual": return 4; case "folders": return 5; }
            return 0;
        }

        private string TourLookName(string key)
        {
            switch (key)
            {
                case "grid": return Loc("LOC_KX_LayoutGrid", "Grid");
                case "list": return Loc("LOC_KX_TourList", "List");
                case "board": return Loc("LOC_KX_LayoutBoard", "Board");
                case "manual": return Loc("LOC_KX_TourManual", "Manual board");
                case "folders": return Loc("LOC_KX_LayoutFolder", "Folder (WIP)");
            }
            return Loc("LOC_KX_TourRow", "Row");
        }

        /// <summary>Coming to the step: what's on now is what's picked.</summary>
        private void TourLookStart()
        {
            tourCommitMode = settings.HomeLayoutMode;
            tourCommitDesign = settings.RowDesign;
            tourPresetWas.Clear();
            tourLookOpen = null;
            TourPickReset();   // (0.99.13: nothing picked when the step opens)
            tourSnapshot = null;
            TourShotsCleanup();
        }

        /// <summary>The preset slot for what's on the home screen now (null: Folder).</summary>
        private string TourSlotNow()
        {
            int m = settings.HomeLayoutMode;
            if (m == 5) return null;
            if (m == 0) return "row" + Math.Max(0, Math.Min(2, settings.RowDesign));
            return "l" + m;
        }

        private static void TourSlotLayout(string slot, out int mode, out int design)
        {
            design = 0;
            if (slot.StartsWith("row", StringComparison.Ordinal)) { mode = 0; int.TryParse(slot.Substring(3), out design); return; }
            int.TryParse(slot.Substring(1), out mode);
        }

        /// <summary>Leaving the step: anything only being looked at goes back to what was picked.</summary>
        private void TourLookLeave()
        {
            if (tourCommitMode < 0) return;
            TourRevert();
            tourLookOpen = null;
            tourCommitMode = -1;
            tourSnapshot = null;
        }

        private void TourRevert()
        {
            try
            {
                foreach (var kv in tourPresetWas.ToList())
                {
                    int m, d;
                    TourSlotLayout(kv.Key, out m, out d);
                    TourApplyLayout(m, d);
                    var st = SlotState(kv.Key, false);
                    int n = PresetNumberOf(kv.Value);
                    if (st != null && st.Chosen != (kv.Value ?? "")) UsePreset(kv.Key, n);
                }
                tourPresetWas.Clear();
                if (tourCommitMode >= 0) TourApplyLayout(tourCommitMode, tourCommitDesign);

            }
            catch (Exception ex) { logger.Warn("Kippix: getting started (putting the look back): " + ex.Message); }
        }

        private void TourApplyLayout(int mode, int design)
        {
            if (settings.HomeLayoutMode == mode && (mode != 0 || settings.RowDesign == design)) return;
            muteTourSounds++;
            try { TourSetLayout(mode, design); }
            finally { muteTourSounds--; }
            BgFollowLayout();   // (its own settings and preset come out now, not at the next tick)
        }

        // ---------------- previews (0.98: photos) ----------------

        private int muteTourSounds;

        /// <summary>The home screen a row would show: its layout's preset slot and the preset ("row0|kx1", "l3|", "folders").</summary>
        private string TourStateFor(string key)
        {
            string slot;
            string chosen = null;
            if (key.StartsWith("look:", StringComparison.Ordinal))
            {
                string k = key.Substring(5);
                if (k == "folders") return "folders";
                int m = TourLookMode(k);
                slot = m == 0 ? "row" + (tourCommitMode == 0 ? tourCommitDesign : 0) : "l" + m;
            }
            else if (key.StartsWith("rt", StringComparison.Ordinal)) slot = "row" + key.Substring(2);
            else if (key.StartsWith("ps", StringComparison.Ordinal))
            {
                if (tourCommitMode == 5) return null;
                slot = tourCommitMode == 0 ? "row" + tourCommitDesign : "l" + tourCommitMode;
                int n;
                if (!int.TryParse(key.Substring(2), out n)) return null;
                chosen = n == 0 ? "" : "kx" + n;
            }
            else return null;
            if (chosen == null)
            {
                string was;
                var st = SlotState(slot, false);
                chosen = tourPresetWas.TryGetValue(slot, out was) ? (was ?? "") : st != null ? st.Chosen ?? "" : "";
            }
            return slot + "|" + chosen;
        }

        /// <summary>A row's drawing (Images\Welcome\look-*.png), for a look without a photo.</summary>
        private string TourDrawingFor(string key)
        {
            string k = key.StartsWith("look:", StringComparison.Ordinal) ? key.Substring(5)
                     : key == "rt1" ? "tall" : key == "rt2" ? "full" : key == "rt0" ? "row"
                     : tourLookOpen ?? "row";
            if (k == "row" && key.StartsWith("ps", StringComparison.Ordinal) && tourCommitMode == 0) k = tourCommitDesign == 1 ? "tall" : tourCommitDesign == 2 ? "full" : "row";
            if (k == "manual") k = "board";
            return "look-" + k;
        }

        /// <summary>(0.98) The pictures 0.97.2–0.97.3 took of your own screen aren't used any more: their folder goes, once.</summary>
        private void TourShotsCleanup()
        {
            try
            {
                string dir = System.IO.Path.Combine(plugin.GetPluginUserDataPath(), "tourshots");
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
            }
            catch (Exception) { }
        }
    }
}
