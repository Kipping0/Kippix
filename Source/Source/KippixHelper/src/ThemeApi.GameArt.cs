using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Playnite.SDK.Models;

namespace KippixHelper
{
    /// <summary>
    /// (1.2.0, issue #84) Edit this game › Choose the art: every background, cover and logo SteamGridDB has for the game, as a
    /// page of pictures; A uses one. The art the game had before Kippix first changed it is kept (ExtensionsData\…\art), as the
    /// first picture on the page, so it can always be put back. The Next background / cover / logo rows (ThemeApi.SgdbArt.cs)
    /// change the art through here too.
    /// </summary>
    public partial class ThemeApi
    {
        private static readonly string[] GameArtKinds = { "hero", "grid", "logo" };
        private string gameArtBusy;   // the picture being fetched ("" / null: none)

        /// <summary>One picture SteamGridDB has: a small copy to look at, and the one to use.</summary>
        private class SgdbPicture { public string Url, Thumb, By; public int W, H; }

        private readonly Dictionary<string, List<SgdbPicture>> sgdbPictures = new Dictionary<string, List<SgdbPicture>>();   // "id|kind", this session

        private string GameArtKindName(string kind)
        {
            return kind == "hero" ? Loc("LOC_KX_ArtBackgrounds", "Backgrounds") : kind == "grid" ? Loc("LOC_KX_ArtCovers", "Covers") : Loc("LOC_KX_ArtLogos", "Logos");
        }

        private string LogoPathFor(Guid id)
        {
            return Path.Combine(api.Paths.ConfigurationPath, "ExtraMetadata", "games", id.ToString(), "Logo.png");
        }

        /// <summary>The full path of the picture a game has now (null: none, or one from the web).</summary>
        private string GameArtNow(Game g, string kind)
        {
            try
            {
                if (kind == "logo") { string p = LogoPathFor(g.Id); return File.Exists(p) ? p : null; }
                string v = kind == "hero" ? g.BackgroundImage : g.CoverImage;
                if (string.IsNullOrEmpty(v) || v.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
                string full = api.Database.GetFullFilePath(v);
                return File.Exists(full) ? full : null;
            }
            catch (Exception) { return null; }
        }

        // ---------------- the art from before ----------------

        private string GameArtKeptDir { get { return Path.Combine(plugin.GetPluginUserDataPath(), "art"); } }

        private string GameArtKept(Guid id, string kind)
        {
            try { return Directory.Exists(GameArtKeptDir) ? Directory.GetFiles(GameArtKeptDir, id + "-" + kind + ".*").FirstOrDefault() : null; }
            catch (Exception) { return null; }
        }

        private void KeepGameArt(Game g, string kind)
        {
            try
            {
                string now = GameArtNow(g, kind);
                if (now == null || GameArtKept(g.Id, kind) != null) return;
                Directory.CreateDirectory(GameArtKeptDir);
                File.Copy(now, Path.Combine(GameArtKeptDir, g.Id + "-" + kind + Path.GetExtension(now)), true);
            }
            catch (Exception ex) { logger.Warn("Kippix: keeping the game's own art: " + ex.Message); }
        }

        // ---------------- SteamGridDB ----------------

        /// <summary>Worker thread. What SteamGridDB has for a game (kept for this session). Still pictures only: PNG and JPEG are
        /// what WPF can show without a codec Windows may not have.</summary>
        private List<SgdbPicture> SgdbPicturesFor(Guid id, int sid, string kind, string key)
        {
            string listKey = id + "|" + kind;
            List<SgdbPicture> list;
            lock (sgdbPictures) if (sgdbPictures.TryGetValue(listKey, out list)) return list;
            string q = kind == "hero" ? "heroes/game/" + sid + "?types=static&mimes=image/png,image/jpeg&nsfw=false&humor=false"
                     : kind == "logo" ? "logos/game/" + sid + "?types=static&mimes=image/png&nsfw=false&humor=false"
                     : "grids/game/" + sid + "?types=static&mimes=image/png,image/jpeg&nsfw=false&humor=false&dimensions=600x900,342x482,660x930";
            var res = SgdbGet(key, q) as Dictionary<string, object>;
            object data;
            var items = res != null && res.TryGetValue("data", out data) ? data as object[] : null;
            list = new List<SgdbPicture>();
            foreach (var o in (items ?? new object[0]).OfType<Dictionary<string, object>>())
            {
                var p = new SgdbPicture { Url = SgdbText(o, "url"), Thumb = SgdbText(o, "thumb") };
                if (!p.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
                if (!p.Thumb.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) p.Thumb = p.Url;
                int.TryParse(SgdbText(o, "width"), out p.W);
                int.TryParse(SgdbText(o, "height"), out p.H);
                object by;
                p.By = o.TryGetValue("author", out by) ? SgdbText(by as Dictionary<string, object>, "name") : "";
                list.Add(p);
            }
            lock (sgdbPictures) sgdbPictures[listKey] = list;
            return list;
        }

        private static string SgdbText(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : "";
        }

        private static byte[] SgdbDownload(string url)
        {
            using (var web = new WebClient())
            {
                web.Headers[HttpRequestHeader.UserAgent] = "Kippix";
                var b = web.DownloadData(url);
                return b == null || b.Length == 0 || b.Length > 40 * 1024 * 1024 ? null : b;
            }
        }

        // ---------------- using a picture ----------------

        /// <summary>Worker thread. Makes a picture the game's background, cover or logo. False: it couldn't be.</summary>
        private bool UseGameArt(Guid id, string kind, byte[] data, string ext)
        {
            var g = api.Database.Games.Get(id);
            if (g == null || data == null) return false;
            KeepGameArt(g, kind);
            if (kind == "logo")
            {
                string file = LogoPathFor(id);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string part = file + ".part";
                File.WriteAllBytes(part, data);
                if (File.Exists(file)) File.Delete(file);
                File.Move(part, file);
                OnUi(() => LogoChanged(id, file));
                return true;
            }

            string temp = Path.Combine(Path.GetTempPath(), "kippix_" + Guid.NewGuid().ToString("N") + (ext == ".jpg" || ext == ".jpeg" ? ext : ".png"));
            string fileId;
            try
            {
                File.WriteAllBytes(temp, data);
                fileId = api.Database.AddFile(temp, id);
            }
            finally { try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { } }
            if (string.IsNullOrEmpty(fileId)) return false;
            bool done = false;
            OnUiSync(() =>
            {
                var game = api.Database.Games.Get(id);
                if (game == null) return;
                string old = kind == "hero" ? game.BackgroundImage : game.CoverImage;
                if (kind == "hero") game.BackgroundImage = fileId; else game.CoverImage = fileId;
                api.Database.Games.Update(game);
                // the picture it replaces (Playnite's own file only, and never one that's still in use)
                if (!string.IsNullOrEmpty(old) && !old.StartsWith("http", StringComparison.OrdinalIgnoreCase) && old != game.CoverImage && old != game.BackgroundImage && old != game.Icon)
                    try { api.Database.RemoveFile(old); } catch (Exception) { }
                if (kind == "hero")
                    try { PreloadSelectedBackground(api.Database.GetFullFilePath(fileId)); } catch (Exception) { }   // (the game page's own copy, and Show wide backgrounds whole)
                done = true;
            });
            return done;
        }

        /// <summary>The logo's file has changed under the same name: everything that remembers the old one lets go, and Extra
        /// Metadata Loader's logos on screen read it again.</summary>
        private void LogoChanged(Guid id, string file)
        {
            Images.Forget(file);
            boardImages.Remove(k => k.StartsWith(file + "|", StringComparison.OrdinalIgnoreCase));
            wideArt.Remove(k => k.StartsWith(id.ToString(), StringComparison.OrdinalIgnoreCase));
            lock (logoGate) logoFits.Remove(id);
            try
            {
                var w = Application.Current != null ? Application.Current.MainWindow : null;
                var game = api.Database.Games.Get(id);
                if (w == null || game == null) return;
                foreach (var holder in UiTools.FindAll<ContentControl>(w).Where(c => c.Name == LogoControlName))
                {
                    var logo = holder.Content;
                    var now = logo != null ? logo.GetType().GetProperty("GameContext") : null;
                    var shown = now != null ? now.GetValue(logo, null) as Game : null;
                    if (shown == null || shown.Id != id) continue;
                    var changed = logo.GetType().GetMethod("GameContextChanged", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(Game), typeof(Game) }, null);
                    if (changed != null) changed.Invoke(logo, new object[] { null, game });
                }
            }
            catch (Exception ex) { logger.Warn("Kippix: showing the new logo: " + ex.Message); }
            RefreshTileArtSoon();
        }

        // ---------------- the page ----------------

        private void OpenGameArt(Guid id, string kind)
        {
            if (id == Guid.Empty) return;
            pageStack.Clear();
            OpenPage("gameart", id + "|" + kind, false);
        }

        private void BuildGameArtPage(string arg)
        {
            string[] parts = (arg ?? "").Split('|');
            Guid id;
            Guid.TryParse(parts[0], out id);
            string kind = parts.Length > 1 && GameArtKinds.Contains(parts[1]) ? parts[1] : "hero";
            var g = api.Database.Games.Get(id);
            if (g == null) { PageStatus = Loc("LOC_KX_ArtGameGone", "That game isn't in your library any more."); return; }
            PageTitle = g.Name;
            PageSub = Loc("LOC_KX_ArtPageSub", "Pictures from SteamGridDB. Choose one to use it.");
            foreach (string k in GameArtKinds)
            {
                string to = k;
                PageChips.Add(new PickRow
                {
                    Key = "art:" + k, Icon = k == "hero" ? "picture" : k == "grid" ? "gallery" : "star", Text = GameArtKindName(k), IsSelected = k == kind,
                    Command = new RelayCommand(_ => { if (to != kind) { OpenPage("gameart", id + "|" + to, false); FocusPageSoon(PageChips.FirstOrDefault(c => c.Key == "art:" + to)); } })
                });
            }

            string kept = GameArtKept(id, kind);
            if (kept != null)
            {
                string file = kept;
                AddGameArtTile(id, kind, Loc("LOC_KX_ArtOriginal", "What it had before"), "", file, "kept", () => File.ReadAllBytes(file), Path.GetExtension(file));
            }
            if (!HasSgdbKey)
            {
                PageStatus = Loc("LOC_KX_ArtNeedsKey", "This needs a free SteamGridDB key. Add it in desktop mode: Add-ons › Extension settings › Kippix Helper.");
                return;
            }
            PageStatus = Loc("LOC_KX_ArtLoading", "Looking on SteamGridDB…");
            int gen = pageGen;
            string key = SgdbKey;
            KippixShared.SafeWork.Queue(_ =>
            {
                List<SgdbPicture> found = null;
                string status = "";
                try
                {
                    int sid = SgdbGameIdFor(g, key);
                    if (sgdbRefused) status = Loc("LOC_KX_SgdbRefused", "SteamGridDB didn't accept the key");
                    else if (sid == 0) status = Loc("LOC_KX_SgdbNotFound", "SteamGridDB doesn't know this game by its name");
                    else found = SgdbPicturesFor(id, sid, kind, key);
                    if (found != null && found.Count == 0) status = Loc("LOC_KX_ArtNone", "SteamGridDB has none for this game yet.");
                }
                catch (Exception ex)
                {
                    logger.Warn("Kippix: SteamGridDB pictures: " + ex.Message);
                    status = Loc("LOC_KX_ArtNoAnswer", "Couldn't reach SteamGridDB. Try again in a bit.");
                }
                OnUi(() =>
                {
                    if (gen != pageGen || pageKey != "gameart") return;
                    PageStatus = status;
                    if (found != null)
                        foreach (var p in found)
                        {
                            var pic = p;
                            AddGameArtTile(id, kind, p.By.Length > 0 ? string.Format(Loc("LOC_KX_ArtBy", "By {0}"), p.By) : "SteamGridDB",
                                           p.W > 0 ? p.W + " × " + p.H : "", p.Thumb, p.Url, () => SgdbDownload(pic.Url), Path.GetExtension(new Uri(pic.Url).AbsolutePath).ToLowerInvariant());
                        }
                    NotifyPage();
                    var f = FocusedPageItem();
                    if (PageTiles.Count > 0 && !(f is PageTile)) FocusPageSoon(PageTiles[0]);
                });
            });
        }

        private void AddGameArtTile(Guid id, string kind, string name, string sub, string picture, string tag, Func<byte[]> read, string ext)
        {
            var t = new PageTile { Name = name, Sub = sub, Tag = tag, ArtWidth = kind == "grid" ? 180 : 400, ArtHeight = kind == "hero" ? 130 : kind == "logo" ? 170 : 270, Whole = kind == "logo" };
            t.Command = new RelayCommand(_ => PressGameArt(t, id, kind, read, ext));
            PageTiles.Add(t);
            int gen = pageGen, px = kind == "grid" ? 260 : 560;
            KippixShared.SafeWork.Queue(_ =>
            {
                if (gen != pageGen) return;
                var img = Images.Load(picture, px);
                if (img != null) OnUi(() => t.Cover = img);
            });
        }

        private void PressGameArt(PageTile tile, Guid id, string kind, Func<byte[]> read, string ext)
        {
            if (!string.IsNullOrEmpty(gameArtBusy)) { PlaySound("back"); return; }
            PlaySound("select");
            gameArtBusy = tile.Tag;
            string was = tile.InUse ? tile.SubBefore : tile.Sub;
            tile.Sub = Loc("LOC_KX_EditMetaBusy", "Downloading…");
            KippixShared.SafeWork.Queue(_ =>
            {
                bool ok = false;
                try { ok = UseGameArt(id, kind, read(), ext); }
                catch (Exception ex) { logger.Warn("Kippix: using a picture: " + ex.Message); }
                finally
                {
                    OnUi(() =>
                    {
                        gameArtBusy = null;
                        foreach (var t in PageTiles) if (t.InUse) { t.InUse = false; t.Sub = t.SubBefore; }
                        tile.SubBefore = was;
                        tile.InUse = ok;
                        tile.Sub = ok ? Loc("LOC_KX_ArtInUse", "In use") : Loc("LOC_KX_ArtNotUsed", "That one didn't work. Try another.");
                    });
                }
            });
        }

        /// <summary>B: back to Edit this game, on the row that opened the page.</summary>
        private bool GameArtBack()
        {
            if (pageKey != "gameart") return false;
            Guid id;
            Guid.TryParse((pageArg ?? "").Split('|')[0], out id);
            PlaySound("back");
            ClosePanels();
            if (id != Guid.Empty) OpenGameEdit(id, "sgdb:choose");
            return true;
        }
    }
}
