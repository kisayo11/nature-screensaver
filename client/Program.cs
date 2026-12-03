using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NatureScreensaver;

internal static class Program
{
    public const string AppVersion = "2.2.6";
    private static readonly object LogLock = new();

    public static void SafeLog(string logPath, string message)
    {
        try
        {
            lock (LogLock)
            {
                if (File.Exists(logPath) && new FileInfo(logPath).Length > 200_000)
                {
                    var tail = File.ReadAllText(logPath);
                    File.WriteAllText(logPath, tail.Length > 20_000 ? tail[^20_000..] : tail);
                }
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n");
            }
        }
        catch { }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        var baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NatureScreensaver");
        Directory.CreateDirectory(baseDir);
        SafeLog(Path.Combine(baseDir, "sync.log"), $"Main started. v{AppVersion} Mode: {(args.Length > 0 ? args[0] : "none")} (Args: {string.Join(" ", args)})");

        ApplicationConfiguration.Initialize();
        var mode = args.Length > 0 ? args[0].ToLowerInvariant() : "/s";

        // 인벤토리 수집 자가 테스트 (/inventory-test)
        if (mode == "/inventory-test")
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            var payload = SystemInventoryCollector.CollectAsync(http, AppVersion, "test", "").GetAwaiter().GetResult();
            var outPath = Path.Combine(baseDir, "inventory-test.json");
            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            File.WriteAllText(outPath, json);
            Console.WriteLine(outPath);
            return;
        }
        
        // 설정 창 또는 정보 표시 (/c)
        if (mode.StartsWith("/c"))
        {
            var settingsPath = Path.Combine(baseDir, "settings.json");
            var lastConfigPath = Path.Combine(baseDir, "last-config.json");
            var logPath = Path.Combine(baseDir, "sync.log");
            var settingsText = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : "없음";
            var lastConfigText = File.Exists(lastConfigPath) ? File.ReadAllText(lastConfigPath) : "없음";
            var logText = File.Exists(logPath) ? File.ReadAllText(logPath) : "로그 없음";
            if (logText.Length > 400) logText = logText.Substring(logText.Length - 400);

            MessageBox.Show($"[네이처 화면보호기 v{AppVersion}]\n\n● 설정 파일 (settings.json):\n{settingsText}\n\n● 최근 로그:\n{logText}", $"네이처 화면보호기 정보 (v{AppVersion})");
            return;
        }

        // 화면보호기 미리보기 창 (/p <hwnd>)
        if (mode.StartsWith("/p"))
        {
            var parent = args.Length > 1 && long.TryParse(args[1], out var handle) ? new IntPtr(handle) : IntPtr.Zero;
            Application.Run(new ScreensaverForm(Screen.PrimaryScreen, true, parent));
            return;
        }

        // 다중 모니터 대응: 연결된 모든 화면에 개별 화면보호기 창 생성
        var screens = Screen.AllScreens;
        if (screens.Length == 0)
        {
            Application.Run(new ScreensaverForm(Screen.PrimaryScreen, true));
            return;
        }

        foreach (var screen in screens)
        {
            var isPrimary = screen.Primary;
            var form = new ScreensaverForm(screen, isPrimary);
            form.Show();
        }

        Application.Run();
    }
}

public sealed class ScreensaverForm : Form
{
    private readonly System.Windows.Forms.Timer _slideTimer = new();
    private readonly System.Windows.Forms.Timer _syncTimer = new();
    private readonly System.Windows.Forms.Timer _animTimer = new();
    private readonly System.Windows.Forms.Timer _clockTimer = new();

    private readonly string _baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NatureScreensaver");
    private readonly string _cacheDir;
    private readonly IntPtr _previewParent;
    private readonly Screen _screen;
    private readonly bool _isPrimary;

    private Config _config = Config.Default();
    private List<SlideItem> _slideItems = [];
    private int _index = -1;
    private Point? _startMouse;
    private string _lastSyncError = "";
    private static volatile string _weatherText = "";
    private static bool _exiting;

    // 크로스페이드(Cross-Fade) 전환용 이미지 및 알파 값
    private Image? _currentImage;
    private Image? _nextImage;
    private float _transitionProgress = 1.0f; // 0.0f ~ 1.0f (1.0f = 전환 완료)

    public ScreensaverForm(Screen? screen = null, bool isPrimary = true, IntPtr previewParent = default)
    {
        _screen = screen ?? Screen.PrimaryScreen ?? Screen.AllScreens.FirstOrDefault()!;
        _isPrimary = isPrimary;
        _previewParent = previewParent;
        _cacheDir = Path.Combine(_baseDir, "cache");
        Directory.CreateDirectory(_cacheDir);

        // 더블 버퍼링 설정 (부드러운 페이드인/아웃 렌더링 및 깜빡임 방지)
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        UpdateStyles();

        FormBorderStyle = FormBorderStyle.None;
        BackColor = Color.Black;

        if (_previewParent == IntPtr.Zero)
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = _screen.Bounds;
            WindowState = FormWindowState.Normal;
            TopMost = true;
            ShowInTaskbar = false;
            if (_isPrimary) Cursor.Hide();
        }
        else
        {
            WindowState = FormWindowState.Normal;
        }

        var startTime = DateTime.UtcNow;
        if (_previewParent == IntPtr.Zero)
        {
            KeyDown += (_, _) => { if ((DateTime.UtcNow - startTime).TotalMilliseconds > 250) ExitScreensaver(); };
            MouseDown += (_, _) => { if ((DateTime.UtcNow - startTime).TotalMilliseconds > 250) ExitScreensaver(); };
            MouseMove += (_, e) => {
                if ((DateTime.UtcNow - startTime).TotalMilliseconds > 500 && _startMouse.HasValue && Distance(_startMouse.Value, e.Location) > 20)
                {
                    ExitScreensaver();
                }
            };
        }

        Load += async (_, _) => {
            AttachPreviewWindow();
            if (_previewParent != IntPtr.Zero)
            {
                await SyncAndStart();
            }
        };

        Shown += async (_, _) => {
            _startMouse = PointToClient(Cursor.Position);
            if (_previewParent == IntPtr.Zero)
            {
                await SyncAndStart();
            }
        };

        // 타이머 이벤트 등록
        _slideTimer.Tick += (_, _) => ShowNext();
        _animTimer.Interval = 20; // 약 50fps
        _animTimer.Tick += (_, _) => UpdateAnimation();

        _clockTimer.Interval = 1000;
        _clockTimer.Tick += (_, _) =>
        {
            // 매초 전체 화면(1920x1080) 재렌더링 대신 하단 캡슐 영역만 부분 갱신하여 CPU 부하 제거
            if (!_animTimer.Enabled)
                Invalidate(new Rectangle(0, Math.Max(0, Height - 90), Width, 90));
        };

        if (_isPrimary)
        {
            _syncTimer.Tick += async (_, _) => await SyncAndStart(false);
        }
    }

    private void ExitScreensaver()
    {
        if (_exiting) return;
        _exiting = true;
        _slideTimer.Stop();
        _animTimer.Stop();
        _clockTimer.Stop();
        _syncTimer.Stop();
        Cursor.Show();
        Application.Exit();
        Environment.Exit(0);
    }

    private void UpdateAnimation()
    {
        _transitionProgress += 0.05f; // 약 400ms 동안 0.0 -> 1.0 도달
        if (_transitionProgress >= 1.0f)
        {
            _transitionProgress = 1.0f;
            _animTimer.Stop();

            var old = _currentImage;
            _currentImage = _nextImage;
            _nextImage = null;
            old?.Dispose();
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        // 배경색
        Color bgColor = Color.Black;
        try 
        {
            if (!string.IsNullOrWhiteSpace(_config.BackgroundColor)) 
                bgColor = ColorTranslator.FromHtml(_config.BackgroundColor);
        }
        catch {}
        using (var bgBrush = new SolidBrush(bgColor))
        {
            g.FillRectangle(bgBrush, ClientRectangle);
        }

        // 1. 현재 슬라이드 그리기
        if (_currentImage != null)
        {
            DrawFitImage(g, _currentImage, 1.0f);
        }

        // 2. 크로스페이드 중인 다음 슬라이드 알파 블렌딩 그리기
        if (_nextImage != null && _transitionProgress < 1.0f)
        {
            DrawFitImage(g, _nextImage, _transitionProgress);
        }

        // 이미지가 아예 없을 때 안내문
        if (_currentImage == null && _nextImage == null)
        {
            using var font = new Font("Malgun Gothic", 16, FontStyle.Regular);
            using var brush = new SolidBrush(Color.FromArgb(160, 255, 255, 255));
            var text = "네이처 화면보호기 슬라이드를 동기화하고 있습니다...";
            var size = g.MeasureString(text, font);
            g.DrawString(text, font, brush, (Width - size.Width) / 2, (Height - size.Height) / 2);
        }

        // 3. 하단 모던 글래스모피즘 상태 바 렌더링 (미리보기가 아닐 때만 렌더링)
        if (_previewParent == IntPtr.Zero)
        {
            DrawModernOverlayBar(g);
        }
    }

    private void DrawFitImage(Graphics g, Image img, float alpha)
    {
        var targetRect = ClientRectangle;
        if (targetRect.Width <= 0 || targetRect.Height <= 0) return;

        // 종횡비 유지 (Contain 모드)
        float imgRatio = (float)img.Width / img.Height;
        float screenRatio = (float)targetRect.Width / targetRect.Height;

        int drawWidth, drawHeight, drawX, drawY;
        if (screenRatio > imgRatio)
        {
            drawHeight = targetRect.Height;
            drawWidth = (int)(drawHeight * imgRatio);
            drawX = targetRect.X + (targetRect.Width - drawWidth) / 2;
            drawY = targetRect.Y;
        }
        else
        {
            drawWidth = targetRect.Width;
            drawHeight = (int)(drawWidth / imgRatio);
            drawX = targetRect.X;
            drawY = targetRect.Y + (targetRect.Height - drawHeight) / 2;
        }

        var destRect = new Rectangle(drawX, drawY, drawWidth, drawHeight);

        if (alpha >= 0.99f)
        {
            g.DrawImage(img, destRect);
        }
        else
        {
            var cm = new ColorMatrix { Matrix33 = Math.Clamp(alpha, 0.0f, 1.0f) };
            using var ia = new ImageAttributes();
            ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
            g.DrawImage(img, destRect, 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
        }
    }

    private void DrawModernOverlayBar(Graphics g)
    {
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var now = DateTime.Now;
        var parts = new List<string>
        {
            now.ToString("HH:mm:ss"),
            now.ToString("M월 d일 (ddd)")
        };

        if (!string.IsNullOrWhiteSpace(_weatherText))
            parts.Add(_weatherText);

        if (!string.IsNullOrWhiteSpace(_config.DDayDate) && DateTime.TryParse(_config.DDayDate, out var targetDate))
        {
            var days = (targetDate.Date - DateTime.Today).Days;
            var ddayVal = days == 0 ? "D-Day" : (days > 0 ? $"D-{days}" : $"D+{Math.Abs(days)}");
            parts.Add(string.IsNullOrWhiteSpace(_config.DDayTitle) ? ddayVal : $"{_config.DDayTitle} {ddayVal}");
        }

        const string sepStr = "  ·  ";
        using var font = new Font("Malgun Gothic", 14.5f, FontStyle.Bold);
        using var textBrush = new SolidBrush(Color.White);
        using var sepBrush = new SolidBrush(Color.FromArgb(135, 255, 255, 255));

        var sf = StringFormat.GenericTypographic;
        var sepSize = g.MeasureString(sepStr, font, PointF.Empty, sf);
        var partSizes = parts.Select(p => g.MeasureString(p, font, PointF.Empty, sf)).ToList();

        float contentW = partSizes.Sum(s => s.Width) + sepSize.Width * Math.Max(0, parts.Count - 1);
        float textH = partSizes[0].Height;

        int padX = 30;
        int pillH = 46;
        int pillW = (int)Math.Ceiling(contentW) + padX * 2;
        int pillX = (Width - pillW) / 2;
        int pillY = Height - pillH - 26;
        var pillRect = new Rectangle(pillX, pillY, pillW, pillH);

        // 하단 중앙 반투명 플로팅 캡슐 (단일 폰트·크기·색상 통일)
        using (var bgBrush = new SolidBrush(Color.FromArgb(180, 10, 24, 18)))
        {
            g.FillRoundedRectangle(bgBrush, pillRect, pillH / 2);
        }
        using (var borderPen = new Pen(Color.FromArgb(50, 255, 255, 255), 1))
        {
            g.DrawRoundedRectangle(borderPen, pillRect, pillH / 2);
        }

        float curX = pillX + padX;
        float textY = pillY + (pillH - textH) / 2f;

        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                g.DrawString(sepStr, font, sepBrush, curX, textY, sf);
                curX += sepSize.Width;
            }
            g.DrawString(parts[i], font, textBrush, curX, textY, sf);
            curX += partSizes[i].Width;
        }

        // 우측 하단 버전 표기 (현장 PC 버전 식별용, 하단 90px 부분 갱신 영역 내 배치)
        using var verFont = new Font("Malgun Gothic", 9f, FontStyle.Regular);
        using var verBrush = new SolidBrush(Color.FromArgb(120, 255, 255, 255));
        var verText = $"v{Program.AppVersion}";
        var verSize = g.MeasureString(verText, verFont, PointF.Empty, sf);
        g.DrawString(verText, verFont, verBrush, Width - verSize.Width - 16, Height - verSize.Height - 12, sf);
    }

    private async Task SyncAndStart(bool startTimers = true)
    {
        await LoadLastConfig();
        RefreshImageList();
        ApplyConfigToTimers();

        if (startTimers)
        {
            ShowNext();
            _slideTimer.Start();
            _clockTimer.Start();
            if (_isPrimary) _syncTimer.Start();
        }

        if (!_isPrimary) return;

        var logPath = Path.Combine(_baseDir, "sync.log");
        try
        {
            var settings = await LoadLocalSettings();
            Program.SafeLog(logPath, $"Sync started. ConfigUrl: {settings.ConfigUrl}");
            
            if (!string.IsNullOrWhiteSpace(settings.ConfigUrl))
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd($"Mozilla/5.0 (Windows NT 10.0; Win64; x64) NatureScreensaver/{Program.AppVersion}");
                http.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true, NoStore = true, MustRevalidate = true };
                
                var cacheBustUrl = settings.ConfigUrl.Contains('?') 
                    ? $"{settings.ConfigUrl}&_cb={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}" 
                    : $"{settings.ConfigUrl}?_cb={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
                    
                var remote = await http.GetFromJsonAsync<Config>(cacheBustUrl);
                Program.SafeLog(logPath, $"Remote fetched. Version: {remote?.Version}, Slides: {remote?.Slides?.Count}");
                
                if (remote?.Slides?.Count > 0 && ShouldDownload(remote))
                {
                    Program.SafeLog(logPath, "Starting DownloadSlides...");
                    await DownloadSlides(http, remote);
                    _config = remote;
                    await WriteJson(Path.Combine(_baseDir, "last-config.json"), remote);
                    RefreshImageList();
                    ApplyConfigToTimers();
                    Program.SafeLog(logPath, $"DownloadSlides finished. Images count: {_slideItems.Count}");
                    _index = -1;
                    ShowNext();
                }

                // 백그라운드 스레드풀에서 완전 비동기 실행 (WinForms UI 스레드 먹통 원천 차단)
                _lastSyncError = "";
                var configUrlCopy = settings.ConfigUrl;
                var versionCopy = remote?.Version ?? _config.Version;
                _ = Task.Run(() => SendHeartbeatAsync(configUrlCopy, versionCopy));
                _ = Task.Run(() => RunMaintenanceTasksAsync(configUrlCopy, versionCopy, logPath));
            }
        }
        catch (Exception ex)
        {
            _lastSyncError = ex.Message;
            Program.SafeLog(logPath, $"SYNC ERROR: {ex.Message}");
            RefreshImageList();
            if (_currentImage == null) ShowNext();
        }
    }

    private async Task RunMaintenanceTasksAsync(string configUrl, string slideVersion, string logPath)
    {
        try
        {
            var uri = new Uri(configUrl);
            var manifestUrl = $"{uri.Scheme}://{uri.Authority}/client-manifest.json?_cb={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"NatureScreensaver/{Program.AppVersion}");

            using var resp = await http.GetAsync(manifestUrl);
            if (!resp.IsSuccessStatusCode) return;

            var serverTimeUtc = resp.Headers.Date;
            var manifest = await resp.Content.ReadFromJsonAsync<ClientManifest>();
            if (manifest == null) return;

            // 0. 실시간 날씨 로드 (30분 캐시)
            var weather = await WeatherFetcher.GetWeatherAsync(http, manifest.WeatherLat, manifest.WeatherLon, _baseDir);
            if (!string.IsNullOrWhiteSpace(weather))
            {
                _weatherText = weather;
                try { BeginInvoke(() => Invalidate()); } catch { }
            }

            // 1. 24시간 주기(또는 IP/버전 변경 시) 어드밴스드 PC 현황 -> 구글 시트 전송
            await RunInventoryIfDueAsync(http, manifest, slideVersion, serverTimeUtc, logPath);

            // 2. 새 앱 버전이 있으면 SHA-256 검증 후 백그라운드 자동 업데이트 스테이징
            await ClientUpdater.TryStageUpdateAsync(http, manifest, Program.AppVersion, _baseDir, logPath);
        }
        catch
        {
            // 관제/업데이트 실패 시 화면보호기 동작에 일체 지장 없음
        }
    }

    private async Task RunInventoryIfDueAsync(HttpClient http, ClientManifest manifest, string slideVersion, DateTimeOffset? serverTimeUtc, string logPath)
    {
        if (string.IsNullOrWhiteSpace(manifest.InventoryWebhookUrl)) return;

        var statePath = Path.Combine(_baseDir, "inventory-state.json");
        var state = File.Exists(statePath) ? (await ReadJson<InventoryState>(statePath) ?? new InventoryState()) : new InventoryState();

        var intervalHours = Math.Max(1, manifest.InventoryIntervalHours);
        var currentIp = SystemInventoryCollector.GetPrimaryInternalIp();
        var dueByTime = (DateTimeOffset.UtcNow - state.LastSentUtc) >= TimeSpan.FromHours(intervalHours);
        var changed = !string.Equals(state.LastInternalIp, currentIp, StringComparison.OrdinalIgnoreCase)
                   || !string.Equals(state.LastAppVersion, Program.AppVersion, StringComparison.OrdinalIgnoreCase);

        if (!dueByTime && !changed) return;

        // 60대 동시 보고 충돌 방지를 위한 짧은 랜덤 지연
        if (dueByTime && !changed)
        {
            await Task.Delay(Random.Shared.Next(1000, 15000));
        }

        var payload = await SystemInventoryCollector.CollectAsync(
            http,
            Program.AppVersion,
            slideVersion,
            _lastSyncError,
            manifest.SoftwareKeywords,
            serverTimeUtc,
            manifest.InventoryApiKey);

        using var postResp = await http.PostAsJsonAsync(manifest.InventoryWebhookUrl, payload);
        if (postResp.IsSuccessStatusCode)
        {
            state.LastSentUtc = DateTimeOffset.UtcNow;
            state.LastInternalIp = payload.InternalIp;
            state.LastAppVersion = Program.AppVersion;
            await WriteJson(statePath, state);
            Program.SafeLog(logPath, "Inventory reported to Google Sheet.");
        }
    }

    private async Task SendHeartbeatAsync(string configUrl, string currentVersion)
    {
        try
        {
            var uri = new Uri(configUrl);
            var heartbeatUrl = $"{uri.Scheme}://{uri.Authority}/api/heartbeat";
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
            var payload = new
            {
                machineName = Environment.MachineName,
                userName = Environment.UserName,
                screenCount = Screen.AllScreens.Length,
                version = currentVersion,
                slidesCount = _slideItems.Count,
                os = Environment.OSVersion.VersionString
            };
            await client.PostAsJsonAsync(heartbeatUrl, payload);
        }
        catch 
        {
            // 하트비트 실패 시 화면보호기 동작에 일체 지장 없음
        }
    }

    private async Task LoadLastConfig()
    {
        var last = Path.Combine(_baseDir, "last-config.json");
        if (File.Exists(last)) _config = await ReadJson<Config>(last) ?? _config;
    }

    private bool ShouldDownload(Config remote)
    {
        if (remote.Version != _config.Version) return true;
        return remote.Slides.Any(s => !File.Exists(Path.Combine(_cacheDir, s.FileName)));
    }

    private void RefreshImageList()
    {
        var validExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp" };
        var list = new List<SlideItem>();

        if (_config?.Slides?.Count > 0)
        {
            foreach (var slide in _config.Slides.OrderBy(s => s.Order))
            {
                if (string.IsNullOrWhiteSpace(slide.FileName)) continue;
                var filePath = Path.Combine(_cacheDir, slide.FileName);
                if (File.Exists(filePath))
                {
                    list.Add(new SlideItem 
                    { 
                        FilePath = filePath, 
                        DurationSeconds = slide.DurationSeconds ?? _config.SlideDurationSeconds 
                    });
                }
            }
        }

        if (list.Count == 0)
        {
            var files = Directory.GetFiles(_cacheDir)
                .Where(f => validExts.Contains(Path.GetExtension(f)))
                .OrderBy(Path.GetFileName);

            foreach (var f in files)
            {
                list.Add(new SlideItem { FilePath = f, DurationSeconds = _config.SlideDurationSeconds });
            }
        }

        _slideItems = list;
    }

    private void ApplyConfigToTimers()
    {
        _syncTimer.Interval = Math.Max(1, _config.UpdateIntervalMinutes) * 60 * 1000;
    }

    private void ShowNext()
    {
        if (_slideItems.Count == 0) RefreshImageList();
        if (_slideItems.Count == 0) return;

        // 슬라이드가 1장뿐이고 이미 표시 중이면 디스크 재로드·크로스페이드 생략
        if (_slideItems.Count == 1 && _currentImage != null && _index == 0) return;

        _index = (_index + 1) % _slideItems.Count;
        var item = _slideItems[_index];

        try
        {
            var bytes = File.ReadAllBytes(item.FilePath);
            using var ms = new MemoryStream(bytes);
            using var raw = Image.FromStream(ms);
            // GDI+ 스트림 의존성 제거: 독립 Bitmap으로 복사해 리페인트 중 예외·깜빡임 방지
            var loaded = new Bitmap(raw);

            // 다음 슬라이드 재생 시간 적용 (개별 슬라이드 설정 우선)
            int duration = Math.Max(3, item.DurationSeconds > 0 ? item.DurationSeconds : _config.SlideDurationSeconds);
            _slideTimer.Interval = duration * 1000;

            // 크로스페이드 트랜지션 시작
            if (_currentImage == null)
            {
                _currentImage = loaded;
                _transitionProgress = 1.0f;
                Invalidate();
            }
            else
            {
                _nextImage?.Dispose();
                _nextImage = loaded;
                _transitionProgress = 0.0f;
                _animTimer.Start();
            }
        }
        catch
        {
            // 파일 로드 실패 시 안전하게 넘어감
        }
    }

    private async Task<LocalSettings> LoadLocalSettings()
    {
        var path = Path.Combine(_baseDir, "settings.json");
        if (!File.Exists(path))
        {
            var settings = LocalSettings.Default();
            await WriteJson(path, settings);
            return settings;
        }
        var loaded = await ReadJson<LocalSettings>(path) ?? LocalSettings.Default();
        if (string.IsNullOrWhiteSpace(loaded.ConfigUrl) || loaded.ConfigUrl.Contains("drive.google.com/uc?export=download&id=11piOInshLojKHr20k9AdROicAHiLQADf"))
        {
            loaded.ConfigUrl = "https://nature-screensaver.vercel.app/config.json";
            await WriteJson(path, loaded);
        }
        return loaded;
    }

    private async Task DownloadSlides(HttpClient http, Config config)
    {
        var temp = Path.Combine(_baseDir, "download");
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);

        foreach (var slide in config.Slides.OrderBy(s => s.Order))
        {
            if (string.IsNullOrWhiteSpace(slide.Url) || string.IsNullOrWhiteSpace(slide.FileName)) continue;
            var bytes = await http.GetByteArrayAsync(slide.Url);
            var safeName = string.Concat(slide.FileName.Split(Path.GetInvalidFileNameChars()));
            await File.WriteAllBytesAsync(Path.Combine(temp, safeName), bytes);
        }

        foreach (var file in Directory.GetFiles(_cacheDir))
        {
            try { File.Delete(file); } catch {}
        }

        foreach (var file in Directory.GetFiles(temp))
        {
            try { File.Move(file, Path.Combine(_cacheDir, Path.GetFileName(file)), true); } catch {}
        }

        try { Directory.Delete(temp, true); } catch {}
    }

    private void AttachPreviewWindow()
    {
        if (_previewParent == IntPtr.Zero) return;
        SetParent(Handle, _previewParent);
        GetClientRect(_previewParent, out var rect);
        Bounds = new Rectangle(0, 0, rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    private static async Task<T?> ReadJson<T>(string path)
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<T>(stream);
    }

    private static async Task WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, value, new JsonSerializerOptions { WriteIndented = true });
    }

    private static double Distance(Point a, Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}

public static class GraphicsExtensions
{
    public static void FillRoundedRectangle(this Graphics g, Brush brush, Rectangle bounds, int cornerRadius)
    {
        using var path = CreateRoundedRectanglePath(bounds, cornerRadius);
        g.FillPath(brush, path);
    }

    public static void DrawRoundedRectangle(this Graphics g, Pen pen, Rectangle bounds, int cornerRadius)
    {
        using var path = CreateRoundedRectanglePath(bounds, cornerRadius);
        g.DrawPath(pen, path);
    }

    private static GraphicsPath CreateRoundedRectanglePath(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int diameter = radius * 2;
        var arc = new Rectangle(bounds.Location, new Size(diameter, diameter));

        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }
}

public sealed class SlideItem
{
    public string FilePath { get; set; } = "";
    public int DurationSeconds { get; set; } = 15;
}

public sealed class LocalSettings
{
    [JsonPropertyName("configUrl")] public string ConfigUrl { get; set; } = "https://nature-screensaver.vercel.app/config.json";
    public static LocalSettings Default() => new();
}

public sealed class Config
{
    [JsonPropertyName("version")] public string Version { get; set; } = "local";
    [JsonPropertyName("updateIntervalMinutes")] public int UpdateIntervalMinutes { get; set; } = 10;
    [JsonPropertyName("slideDurationSeconds")] public int SlideDurationSeconds { get; set; } = 15;
    [JsonPropertyName("backgroundColor")] public string BackgroundColor { get; set; } = "#050505";
    [JsonPropertyName("fitMode")] public string FitMode { get; set; } = "contain";
    [JsonPropertyName("notice")] public string Notice { get; set; } = "";
    [JsonPropertyName("dDayTitle")] public string? DDayTitle { get; set; } = "4주기 인증평가";
    [JsonPropertyName("dDayDate")] public string? DDayDate { get; set; }
    [JsonPropertyName("slides")] public List<Slide> Slides { get; set; } = [];
    public static Config Default() => new();
}

public sealed class Slide
{
    [JsonPropertyName("order")] public int Order { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("fileName")] public string FileName { get; set; } = "";
    [JsonPropertyName("url")] public string Url { get; set; } = "";
    [JsonPropertyName("durationSeconds")] public int? DurationSeconds { get; set; }
}
