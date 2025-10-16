// Fullscreen-only JSON5 launcher — optimized for minimal resources
// - Manual layout on a content panel (pixel-precise columns/rows).
// - Vertical-only scroll host; no horizontal scrollbar.
// - Centered grid on any resolution/ultrawide.
// - Transparent spacers: {} adds empty space with no border.
// - Background color via config `background`: "#RRGGBB" or "#AARRGGBB".
// - Per-app `showArrow: true|false` controls shortcut arrow overlay.
//   * If omitted, default behavior: overlay only for .lnk files.
//   * Custom icon files ignore showArrow (no overlay composited).
// - Arrow keys + Enter navigation; controller works if mapped to keyboard.
// - Auto-generate commented config.json5 on first run + small banner.
// - Icon bitmap caching; neutral placeholder (no orange).
// - Borderless fullscreen; kept open indefinitely.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Forms;

public class FullscreenLauncher : Form {
    // Scroll host (provides vertical scroll only) and manual layout surface
    private readonly Panel scrollHost = new Panel();
    private readonly Panel content = new Panel();

    private readonly string baseDir = AppContext.BaseDirectory;
    private readonly string configPath;
    private Config config = new Config { Columns = 3, Rows = 1, Background = "#111111", Apps = new() };

    // Cache for final, sized bitmaps to avoid re-extracting icons
    private static readonly Dictionary<string, Image> IconCache = new();

    // Keyboard nav support
    private readonly List<Button> tiles = new();

    // First-run banner
    private bool justGeneratedConfig = false;

    public FullscreenLauncher() {
        // --- Fullscreen setup ---
        FormBorderStyle = FormBorderStyle.None;
        Bounds = Screen.PrimaryScreen.Bounds;
        TopMost = true;
        Cursor.Hide();
        KeyPreview = true;
        KeyDown += HandleKeyNav;
        Resize += (_, __) => BuildGrid();  // just in case the window resizes

        // Host handles scrolling and centering
        scrollHost.Dock = DockStyle.Fill;
        scrollHost.AutoScroll = true;
        scrollHost.HorizontalScroll.Enabled = false;   // vertical-only
        scrollHost.HorizontalScroll.Visible = false;
        Controls.Add(scrollHost);

        // Content panel is manually positioned/sized inside the host
        content.BackColor = Color.Transparent;
        content.Margin = new Padding(0);
        scrollHost.Controls.Add(content);

        configPath = Path.Combine(baseDir, "config.json5");
        if (!File.Exists(configPath)) GenerateDefaultConfig();
        LoadConfig();

        // Apply background color from config
        var bg = ParseHexColor(config.Background ?? "#111111");
        BackColor = bg;
        scrollHost.BackColor = bg;

        BuildGrid();

        if (justGeneratedConfig) ShowFirstRunBanner();

        TrimWorkingSet();
        try {
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
            ShowInTaskbar = false; // keeps it out of the Windows taskbar
        } catch { /* ignore permission issues */ }
    }

    // ---- Config I/O ----

    private void GenerateDefaultConfig() {
        justGeneratedConfig = true;

        var sb = new StringBuilder();
        sb.AppendLine("// Auto-generated launcher configuration (JSON5)");
        sb.AppendLine("// Configure the visible grid with 'columns' and 'rows'.");
        sb.AppendLine("// If you have more apps than columns*rows, scrolling will be enabled.");
        sb.AppendLine("// 'background' accepts hex like '#111111' or '#FF112233' (AARRGGBB).");
        sb.AppendLine("// App entries: { icon: 'icons/app.ico', path: 'C:/Path/App.lnk', showArrow: false } or { path: 'C:/App.exe' }");
        sb.AppendLine("// Use { } to insert an empty spacer cell.");
        sb.AppendLine("{");
        sb.AppendLine("  columns: 3,");
        sb.AppendLine("  rows: 1,");
        sb.AppendLine("  background: '#0f0f0f',");
        sb.AppendLine("  apps: [");
        sb.AppendLine("    // { path: 'C:/Program Files/App/App.exe' },");
        sb.AppendLine("    // { path: 'C:/Apps/HC/HC.lnk', showArrow: true },");
        sb.AppendLine("    // {} // optional spacer");
        sb.AppendLine("    //{ path: 'uwp:Microsoft.GamingApp_8wekyb3d8bbwe!App', icon: 'icons/xbox.ico', showArrow: false }");
        sb.AppendLine("  ],");
        sb.AppendLine("}");
        File.WriteAllText(configPath, sb.ToString(), Encoding.UTF8);
    }

    private void LoadConfig() {
        var raw = File.ReadAllText(configPath, Encoding.UTF8);
        var normalized = Json5.Normalize(raw);
        var opts = new JsonSerializerOptions {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };
        try {
            var cfg = JsonSerializer.Deserialize<Config>(normalized, opts);
            if (cfg != null && cfg.Apps != null) config = cfg;
        } catch (Exception ex) {
            MessageBox.Show($"Config parse error:\n{ex.Message}", "JSON5 Error",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ---- Layout / Build ----

    private void BuildGrid() {
        int cols = Math.Max(1, config.Columns);
        int rowsVisible = Math.Max(1, config.Rows);

        // Geometry constants
        const int GAP = 16; // space between tiles
        const int PAD = 8;  // outer padding

        // Compute tile size so that exactly 'cols' x 'rowsVisible' fit in the viewport
        int availW = scrollHost.ClientSize.Width - PAD * 2 - GAP * (cols - 1);
        int availH = scrollHost.ClientSize.Height - PAD * 2 - GAP * (rowsVisible - 1);
        int tileSize = Math.Max(32, Math.Min(availW / cols, availH / rowsVisible));
        int iconSize = Math.Max(24, tileSize - 20);

        // Row count needed
        int appCount = Math.Max(1, config.Apps.Count);
        int totalRows = (int)Math.Ceiling(appCount / (float)cols);

        // Exact content size
        int contentW = cols * tileSize + (cols - 1) * GAP;
        int contentH = totalRows * tileSize + (totalRows - 1) * GAP;

        // Center horizontally
        int left = Math.Max(PAD, (scrollHost.ClientSize.Width - contentW) / 2);

        // If content exceeds visible rows, top-align; otherwise, vertical center
        int top;
        if (totalRows > rowsVisible) {
            top = PAD;
        } else {
            int visibleBlockH = rowsVisible * tileSize + (rowsVisible - 1) * GAP;
            top = Math.Max(PAD, (scrollHost.ClientSize.Height - visibleBlockH) / 2);
        }

        // Size & position content surface
        content.SuspendLayout();
        content.Location = new Point(left, top);
        content.Size = new Size(contentW, contentH);
        content.Controls.Clear();
        tiles.Clear();

        // Build tiles with precise coordinates
        int i = 0;
        foreach (var app in config.Apps) {
            int col = i % cols;
            int row = i / cols;
            int x = col * (tileSize + GAP);
            int y = row * (tileSize + GAP);

            Control tile;

            // Transparent spacer
            if (string.IsNullOrWhiteSpace(app.Path) && string.IsNullOrWhiteSpace(app.Icon)) {
                tile = new Panel {
                    Size = new Size(tileSize, tileSize),
                    Location = new Point(x, y),
                    BackColor = Color.Transparent,
                    TabStop = false
                };
            } else {
                var img = ResolveIcon(app, iconSize);
                var btn = new Button {
                    Size = new Size(tileSize, tileSize),
                    Location = new Point(x, y),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.FromArgb(0x1e, 0x1e, 0x1e),
                    ImageAlign = ContentAlignment.MiddleCenter,
                    Image = img,
                    TabStop = true
                };
                btn.FlatAppearance.BorderSize = 0;

                if (!string.IsNullOrWhiteSpace(app.Path)) {
                    string target = app.Path.Trim();
                    btn.Click += (_, __) => {
                        try {
                            if (IsUwp(target)) {
                                LaunchUwp(GetAumid(target));
                            } else if (IsShellUri(target)) {
                                // e.g., ms-xbox://, ms-windows-store://, etc.
                                Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
                            } else {
                                string launchPath = ResolvePath(target);
                                Process.Start(new ProcessStartInfo { FileName = launchPath, UseShellExecute = true });
                            }
                        } catch (Exception ex) {
                            MessageBox.Show($"Failed to launch:\n{ex.Message}", "Error",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    };
                } else {
                    btn.Enabled = false;
                }

                tiles.Add(btn);
                tile = btn;
            }

            content.Controls.Add(tile);
            i++;
        }

        content.ResumeLayout(false);

        // Focus first tile for immediate keyboard/controller action
        if (tiles.Count > 0 && !tiles.Exists(b => b.Focused)) tiles[0].Focus();

        // Vertical-only scroll (width=0 prevents horizontal scrollbar)
        scrollHost.AutoScrollMinSize = new Size(0, contentH + top + PAD);
    }

    // ---- Keyboard / Controller (via keyboard mapping) ----

    private void HandleKeyNav(object? sender, KeyEventArgs e) {
        if (tiles.Count == 0) return;

        // Activate with Enter/Space
        if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) && ActiveControl is Button abtn) {
            abtn.PerformClick();
            e.Handled = true;
            return;
        }

        // Move focus with arrows
        int cols = Math.Max(1, config.Columns);
        int cur = tiles.FindIndex(b => b.Focused);
        if (cur < 0) cur = 0;

        int next = cur;
        switch (e.KeyCode) {
            case Keys.Right: next = Math.Min(cur + 1, tiles.Count - 1); break;
            case Keys.Left:  next = Math.Max(cur - 1, 0); break;
            case Keys.Down:  next = Math.Min(cur + cols, tiles.Count - 1); break;
            case Keys.Up:    next = Math.Max(cur - cols, 0); break;
            default: return;
        }


        if (next != cur) {
            tiles[next].Focus();
            scrollHost.ScrollControlIntoView(tiles[next]);
            e.Handled = true;
        }
    }

    // ---- Helpers ----

    private static bool IsUwp(string s) {
        return s.StartsWith("uwp:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetAumid(string s) {
        if (s.StartsWith("uwp:", StringComparison.OrdinalIgnoreCase)) return s.Substring(4);
        const string prefix = "shell:AppsFolder\\";
        if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return s.Substring(prefix.Length);
        return s;
    }

    private static void LaunchUwp(string aumid) {
        // Explorer knows how to activate UWP packages via their AUMID.
        Process.Start(new ProcessStartInfo {
            FileName = "explorer.exe",
            Arguments = $"shell:AppsFolder\\{aumid}",
            UseShellExecute = true
        });
    }

    private static bool IsShellUri(string s) {
        if (string.IsNullOrWhiteSpace(s)) return false;

        // Treat Windows file paths as files, not URIs
        // e.g., C:\..., D:/..., \\server\share\...
        if (s.Length >= 3 && char.IsLetter(s[0]) && s[1] == ':' && (s[2] == '\\' || s[2] == '/')) return false;
        if (s.StartsWith(@"\\") || s.StartsWith("//")) return false;

        // True only for real URI/protocol schemes like ms-xbox:, shell:, etc.
        int colon = s.IndexOf(':');
        if (colon <= 0) return false;
        for (int i = 0; i < colon; i++) {
            char c = s[i];
            bool ok = char.IsLetterOrDigit(c) || c == '+' || c == '.' || c == '-';
            if (!ok) return false;
        }
        return true;
    }

    private Image ResolveIcon(AppEntry app, int iconSize) {
        // 1) explicit icon path wins
        if (!string.IsNullOrWhiteSpace(app.Icon)) {
            var p = ResolvePath(app.Icon!);
            if (File.Exists(p)) return GetCachedBitmap(p, iconSize, () => LoadCustomIconBitmap(p, iconSize));
        }

        // 2) target path
        if (!string.IsNullOrWhiteSpace(app.Path)) {
            string target = app.Path!.Trim();

            // For UWP/AppsFolder/protocol URIs, don't attempt Shell icon extraction.
            if (IsUwp(target) || IsShellUri(target)) {
                return Placeholder(iconSize);
            }

            // Otherwise treat as a filesystem path and try to extract the icon.
            var p = ResolvePath(target);

            // Per-app showArrow logic:
            // - if showArrow is provided, use it
            // - otherwise, default to overlay only for .lnk files
            bool overlay = app.ShowArrow ?? Path.GetExtension(p).Equals(".lnk", StringComparison.OrdinalIgnoreCase);

            return GetCachedBitmap($"__lnk__::{p}|overlay={overlay}", iconSize,
                () => ShellIcon.GetLargeIconBitmapForPath(p, overlay) ?? Placeholder(iconSize));
        }
        // 3) placeholder
        return Placeholder(iconSize);
    }


    private static Image GetCachedBitmap(string key, int size, Func<Image?> factory) {
        string cacheKey = $"{key}|{size}";
        if (IconCache.TryGetValue(cacheKey, out var img)) return img;
        var created = factory() ?? Placeholder(size);
        var sized = new Bitmap(created, new Size(size, size)); // ensure exact size
        IconCache[cacheKey] = sized;
        return sized;
    }

    private static Image LoadCustomIconBitmap(string iconPath, int size) {
        try {
            var ext = Path.GetExtension(iconPath).ToLowerInvariant();
            if (ext == ".ico") {
                using var fs = File.OpenRead(iconPath);
                using var ico = new Icon(fs, new Size(size, size));
                return ico.ToBitmap();
            }
            return Image.FromFile(iconPath);
        } catch { return Placeholder(size); }
    }

    private static Image Placeholder(int size) {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.FromArgb(0x33, 0x33, 0x33)); // neutral square, no border
        return bmp;
    }

    private string ResolvePath(string path) =>
        Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(baseDir, path));

    // Hex color parser: #RRGGBB or #AARRGGBB
    private static Color ParseHexColor(string hex) {
        if (string.IsNullOrWhiteSpace(hex)) return Color.Black;
        hex = hex.Trim();
        if (hex.StartsWith("#")) hex = hex[1..];
        try {
            if (hex.Length == 6) {
                byte r = Convert.ToByte(hex[..2], 16);
                byte g = Convert.ToByte(hex.Substring(2, 2), 16);
                byte b = Convert.ToByte(hex.Substring(4, 2), 16);
                return Color.FromArgb(r, g, b);
            } else if (hex.Length == 8) {
                byte a = Convert.ToByte(hex[..2], 16);
                byte r = Convert.ToByte(hex.Substring(2, 2), 16);
                byte g = Convert.ToByte(hex.Substring(4, 2), 16);
                byte b = Convert.ToByte(hex.Substring(6, 2), 16);
                return Color.FromArgb(a, r, g, b);
            }
        } catch { }
        return Color.Black;
    }

    private void ShowFirstRunBanner() {
        var banner = new Panel {
            Dock = DockStyle.Top,
            Height = 42,
            BackColor = Color.FromArgb(40, 40, 40)
        };
        var lbl = new Label {
            Dock = DockStyle.Fill,
            ForeColor = Color.White,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 9f, FontStyle.Regular),
            Text = $"Created config.json5 at: {configPath}. Edit it to add apps."
        };
        banner.Controls.Add(lbl);
        Controls.Add(banner);
        banner.BringToFront();

        var t = new System.Windows.Forms.Timer { Interval = 6000 };
        EventHandler hide = (_, __) => { t.Stop(); t.Dispose(); if (!banner.IsDisposed) banner.Dispose(); };
        t.Tick += hide;
        banner.Click += hide;
        lbl.Click += hide;
        t.Start();
    }

    private static void TrimWorkingSet() {
        try {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
        } catch { /* best-effort */ }
    }

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, int minimumWorkingSetSize, int maximumWorkingSetSize);

    // ---- Entry point ----

    [STAThread]
    public static void Main() {
        ApplicationConfiguration.Initialize();
        Application.Run(new FullscreenLauncher());
    }

    // ---- Types ----

    private class Config {
        [JsonPropertyName("columns")] public int Columns { get; set; } = 3;
        [JsonPropertyName("rows")] public int Rows { get; set; } = 1;
        [JsonPropertyName("background")] public string? Background { get; set; } = "#111111";
        [JsonPropertyName("apps")] public List<AppEntry> Apps { get; set; } = new();
    }

    private class AppEntry {
        [JsonPropertyName("icon")] public string? Icon { get; set; }
        [JsonPropertyName("path")] public string? Path { get; set; }
        [JsonPropertyName("showArrow")] public bool? ShowArrow { get; set; } // null = default behavior
    }
}

// ---- Shell icon extraction (single call per target, then cached) ----
internal static class ShellIcon {
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x00000000;
    private const uint SHGFI_LINKOVERLAY = 0x000008000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
        ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Image? GetLargeIconBitmapForPath(string path, bool showArrow) {
        var info = new SHFILEINFO();

        // Base flags
        uint flags = SHGFI_ICON | SHGFI_LARGEICON;

        // Add overlay arrow only if caller requests AND the file is a .lnk
        if (showArrow && Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
            flags |= SHGFI_LINKOVERLAY;

        IntPtr res = SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf(info), flags);
        if (res == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;

        try {
            using var ic = (Icon)Icon.FromHandle(info.hIcon).Clone();
            return ic.ToBitmap();
        } finally {
            DestroyIcon(info.hIcon);
        }
    }
}

// ---- Tiny JSON5 normalizer (comments, single quotes, unquoted keys, trailing commas) ----
internal static class Json5 {
    public static string Normalize(string src) {
        var noComments = StripComments(src);
        var singlesToDoubles = ConvertSingleQuotedStrings(noComments);
        var quotedKeys = QuoteUnquotedKeys(singlesToDoubles);
        var noTrailing = Regex.Replace(quotedKeys, @",\s*(\}|])", "$1");
        return noTrailing;
    }

    private static string StripComments(string s) {
        var sb = new StringBuilder(s.Length);
        bool inDQ = false, inSQ = false, esc = false, inLine = false, inBlock = false;
        for (int i = 0; i < s.Length; i++) {
            char c = s[i];
            char next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (inLine) { if (c == '\r' || c == '\n') { inLine = false; sb.Append(c); } continue; }
            if (inBlock) { if (c == '*' && next == '/') { inBlock = false; i++; } continue; }
            if (!inDQ && !inSQ) {
                if (c == '/' && next == '/') { inLine = true; i++; continue; }
                if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            }
            sb.Append(c);
            if (inDQ) { if (esc) esc = false; else if (c == '\\') esc = true; else if (c == '"') inDQ = false; }
            else if (inSQ) { if (esc) esc = false; else if (c == '\\') esc = true; else if (c == '\'') inSQ = false; }
            else { if (c == '"') inDQ = true; else if (c == '\'') inSQ = true; }
        }
        return sb.ToString();
    }

    private static string ConvertSingleQuotedStrings(string s) {
        var sb = new StringBuilder(s.Length);
        bool inDQ = false, inSQ = false, esc = false;
        for (int i = 0; i < s.Length; i++) {
            char c = s[i];
            if (inSQ) {
                if (esc) { sb.Append(c == '"' ? "\\\"" : "\\" + c); esc = false; }
                else if (c == '\\') esc = true;
                else if (c == '\'') sb.Append('"');
                else if (c == '"') sb.Append("\\\"");
                else sb.Append(c);
                continue;
            }
            if (inDQ) {
                if (esc) { sb.Append(c); esc = false; }
                else if (c == '\\') { sb.Append(c); esc = true; }
                else if (c == '"') { sb.Append(c); inDQ = false; }
                else sb.Append(c);
                continue;
            }
            if (c == '\'') { sb.Append('"'); inSQ = true; }
            else if (c == '"') { sb.Append(c); inDQ = true; }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static string QuoteUnquotedKeys(string s) {
        var pattern = new Regex(@"(?<=\{|,)\s*([A-Za-z_\$][A-Za-z0-9_\$\-]*)\s*:", RegexOptions.Compiled);
        return pattern.Replace(s, m => $" \"{m.Groups[1].Value}\":");
    }
}
