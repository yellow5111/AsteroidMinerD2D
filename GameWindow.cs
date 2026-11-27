using System.Diagnostics;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using DWriteFontStyle = Vortice.DirectWrite.FontStyle;

namespace AsteroidMinerD2D;

enum GameState { MainMenu, Playing, Paused, GameOver }

readonly record struct MenuButton(string Label, Rect Bounds, Action OnClick);

sealed class AsteroidEntity
{
    public Vector2 Pos;
    public Vector2 Vel;
    public float Radius;
    public float Angle;
    public float Spin;
    public int Hp;
    public int MaxHp;
    public int Variant;
    public float HitFlash;
    public AsteroidType Type;
}

sealed class LaserEntity
{
    public Vector2 Pos;
    public float Speed;
    public int Damage;
}

sealed class OreEntity
{
    public Vector2 Pos;
    public Vector2 Vel;
    public float Angle;
    public int Value;
    public AsteroidType Type;
}

sealed class ParticleEntity
{
    public Vector2 Pos;
    public Vector2 Vel;
    public float Life;
    public float MaxLife;
    public float Size;
    public Color4 Color;
}

sealed class StarEntity
{
    public float X, Y, Speed, Size, Brightness;
}

sealed class GameWindow : Form
{
    // Virtual coordinate system (scales cleanly to any resolution / aspect ratio)
    const float VirtualWidth = 1280f;
    const float VirtualHeight = 720f;
    const float HudHeight = 84f;
    const float PlayHeight = VirtualHeight - HudHeight;
    const string HudFontFamily = "Consolas";
    const int RecreateTargetHr = unchecked((int)0x8899000C);

    // Direct2D / DirectWrite resources
    ID2D1Factory? _d2DFactory;
    IDWriteFactory? _dwFactory;
    ID2D1HwndRenderTarget? _rt;
    ID2D1SolidColorBrush? _brush;
    IDWriteTextFormat? _hudFont;
    IDWriteTextFormat? _smallFont;
    IDWriteTextFormat? _buttonFont;
    IDWriteTextFormat? _subtitleFont;
    IDWriteTextFormat? _titleFont;
    SpriteAtlas? _sprites;

    // Viewport scaling & fullscreen state
    float _viewScale = 1f;
    float _viewOffsetX;
    float _viewOffsetY;
    bool _isFullscreen;
    Rectangle _windowedBounds = new(100, 100, 1280, 720);

    // Timing & input
    readonly System.Windows.Forms.Timer _timer;
    readonly Stopwatch _frameWatch = new();
    readonly HashSet<Keys> _keysDown = [];
    readonly Random _rng = new();
    Vector2 _mouseVirtualPos;
    bool _mouseFireHeld;

    // Game & menu state
    GameState _state = GameState.MainMenu;
    int _menuSelectedIndex;
    Vector2 _playerPos;
    float _playerBank;
    int _hull, _maxHull;
    int _credits, _totalEarned, _minedCount;
    int _laserDamage, _cannonLevel, _magnetLevel;
    float _fireCooldown, _spawnTimer, _elapsedTime, _shakeTime, _statusTimer;
    bool _autoFire;
    string _statusMessage = "";

    readonly List<AsteroidEntity> _asteroids = [];
    readonly List<LaserEntity> _lasers = [];
    readonly List<OreEntity> _ores = [];
    readonly List<ParticleEntity> _particles = [];
    readonly List<StarEntity> _stars = [];
    readonly Rect[] _shopButtonRects = new Rect[4];

    public GameWindow()
    {
        Text = "Asteroid Miner — Direct2D";
        ClientSize = new System.Drawing.Size(1280, 720);
        MinimumSize = new System.Drawing.Size(640, 360);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.UserPaint, true);

        _timer = new System.Windows.Forms.Timer { Interval = 15 };
        _timer.Tick += OnGameTick;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _windowedBounds = Bounds;
        SetFullscreen(true);
        InitializeDirect2D();
        UpdateViewport();
        EnterMainMenu();
        _frameWatch.Start();
        _timer.Start();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_rt is not null)
            RenderFrame();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_rt is not null && ClientSize is { Width: > 0, Height: > 0 })
            _rt.Resize(new SizeI(ClientSize.Width, ClientSize.Height));
        UpdateViewport();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        _keysDown.Clear();
        _mouseFireHeld = false;
        if (_state == GameState.Playing)
            EnterPause();
    }

    void SetFullscreen(bool fullscreen)
    {
        if (_isFullscreen == fullscreen && IsHandleCreated) return;
        _isFullscreen = fullscreen;

        if (fullscreen)
        {
            if (WindowState == FormWindowState.Normal)
                _windowedBounds = Bounds;

            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = Screen.FromControl(this).Bounds;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            WindowState = FormWindowState.Normal;
            Bounds = _windowedBounds;
        }

        UpdateViewport();
    }

    void UpdateViewport()
    {
        float cw = Math.Max(1, ClientSize.Width);
        float ch = Math.Max(1, ClientSize.Height);
        _viewScale = MathF.Min(cw / VirtualWidth, ch / VirtualHeight);
        _viewOffsetX = (cw - VirtualWidth * _viewScale) * 0.5f;
        _viewOffsetY = (ch - VirtualHeight * _viewScale) * 0.5f;
    }

    Matrix3x2 GetViewportTransform() =>
        Matrix3x2.CreateScale(_viewScale) * Matrix3x2.CreateTranslation(_viewOffsetX, _viewOffsetY);

    Vector2 ScreenToVirtual(int x, int y) => new(
        (x - _viewOffsetX) / MathF.Max(0.0001f, _viewScale),
        (y - _viewOffsetY) / MathF.Max(0.0001f, _viewScale));

    static bool ContainsPoint(Rect rect, Vector2 p) =>
        p.X >= rect.X && p.X <= rect.X + rect.Width && p.Y >= rect.Y && p.Y <= rect.Y + rect.Height;

    // --- State Transitions & Menu Definitions ---

    void EnterMainMenu()
    {
        _state = GameState.MainMenu;
        _menuSelectedIndex = 0;
        _keysDown.Clear();
        _mouseFireHeld = false;
        _lasers.Clear();
        _ores.Clear();
        _particles.Clear();
        _asteroids.Clear();

        InitStars();
        for (int i = 0; i < 9; i++)
        {
            SpawnAsteroid();
            _asteroids[^1].Pos.Y = (float)_rng.NextDouble() * VirtualHeight;
        }
    }

    void StartNewGame()
    {
        _state = GameState.Playing;
        _keysDown.Clear();
        _mouseFireHeld = false;

        _playerPos = new Vector2(VirtualWidth * 0.5f, PlayHeight - 76f);
        _playerBank = 0f;
        _maxHull = 100;
        _hull = _maxHull;
        _credits = 0;
        _totalEarned = 0;
        _minedCount = 0;
        _laserDamage = 1;
        _cannonLevel = 1;
        _magnetLevel = 0;
        _fireCooldown = 0.2f;
        _spawnTimer = 0.6f;
        _shakeTime = 0f;
        _autoFire = false;

        _asteroids.Clear();
        _lasers.Clear();
        _ores.Clear();
        _particles.Clear();
        InitStars();

        SetStatus("WASD/Arrows: Fly | Space/Click: Shoot | F: Auto-Fire | P/Esc: Pause | F11: Fullscreen", 6f);
    }

    void EnterPause()
    {
        _state = GameState.Paused;
        _menuSelectedIndex = 0;
        _keysDown.Clear();
        _mouseFireHeld = false;
    }

    void ResumeGame()
    {
        _state = GameState.Playing;
        _keysDown.Clear();
        _mouseFireHeld = false;
    }

    void EnterGameOver()
    {
        _state = GameState.GameOver;
        _menuSelectedIndex = 0;
        _keysDown.Clear();
        _mouseFireHeld = false;
    }

    MenuButton[] GetActiveMenuButtons()
    {
        string displayLabel = _isFullscreen ? "DISPLAY: FULLSCREEN" : "DISPLAY: WINDOWED";
        const float btnW = 320f;
        const float btnH = 48f;
        const float gap = 14f;
        float x = (VirtualWidth - btnW) * 0.5f;

        return _state switch
        {
            GameState.MainMenu =>
            [
                new MenuButton("START MINING", new Rect(x, 385f, btnW, btnH), StartNewGame),
                new MenuButton(displayLabel, new Rect(x, 385f + (btnH + gap), btnW, btnH), () => SetFullscreen(!_isFullscreen)),
                new MenuButton("QUIT", new Rect(x, 385f + (btnH + gap) * 2f, btnW, btnH), Close)
            ],
            GameState.Paused =>
            [
                new MenuButton("RESUME", new Rect(x, 250f, btnW, btnH), ResumeGame),
                new MenuButton("RESTART RUN", new Rect(x, 250f + (btnH + gap), btnW, btnH), StartNewGame),
                new MenuButton(displayLabel, new Rect(x, 250f + (btnH + gap) * 2f, btnW, btnH), () => SetFullscreen(!_isFullscreen)),
                new MenuButton("MAIN MENU", new Rect(x, 250f + (btnH + gap) * 3f, btnW, btnH), EnterMainMenu),
                new MenuButton("QUIT", new Rect(x, 250f + (btnH + gap) * 4f, btnW, btnH), Close)
            ],
            GameState.GameOver =>
            [
                new MenuButton("PLAY AGAIN", new Rect(x, 385f, btnW, btnH), StartNewGame),
                new MenuButton("MAIN MENU", new Rect(x, 385f + (btnH + gap), btnW, btnH), EnterMainMenu),
                new MenuButton("QUIT", new Rect(x, 385f + (btnH + gap) * 2f, btnW, btnH), Close)
            ],
            _ => []
        };
    }

    // --- Input Handling ---

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        e.SuppressKeyPress = true;

        // Global fullscreen toggle
        if (e.KeyCode == Keys.F11 || (e.Alt && e.KeyCode == Keys.Enter))
        {
            SetFullscreen(!_isFullscreen);
            return;
        }

        if (_state != GameState.Playing)
        {
            HandleMenuKeyDown(e.KeyCode);
            return;
        }

        _keysDown.Add(e.KeyCode);

        switch (e.KeyCode)
        {
            case Keys.Escape:
            case Keys.P:
                EnterPause();
                break;
            case Keys.F:
                _autoFire = !_autoFire;
                SetStatus(_autoFire ? "Auto-Fire: ON" : "Auto-Fire: OFF", 2.0f);
                break;
            case Keys.D1:
            case Keys.NumPad1:
                BuyPowerUpgrade();
                break;
            case Keys.D2:
            case Keys.NumPad2:
                BuyCannonUpgrade();
                break;
            case Keys.D3:
            case Keys.NumPad3:
                BuyMagnetUpgrade();
                break;
            case Keys.D4:
            case Keys.NumPad4:
                BuyRepair();
                break;
        }
    }

    void HandleMenuKeyDown(Keys key)
    {
        var buttons = GetActiveMenuButtons();
        if (buttons.Length == 0) return;

        if (_state == GameState.Paused && key is Keys.Escape or Keys.P)
        {
            ResumeGame();
            return;
        }

        if (_state == GameState.MainMenu && key == Keys.Escape)
        {
            Close();
            return;
        }

        if (_state == GameState.GameOver)
        {
            if (key == Keys.R) { StartNewGame(); return; }
            if (key == Keys.Escape) { EnterMainMenu(); return; }
        }

        switch (key)
        {
            case Keys.W:
            case Keys.Up:
                _menuSelectedIndex = (_menuSelectedIndex - 1 + buttons.Length) % buttons.Length;
                break;
            case Keys.S:
            case Keys.Down:
                _menuSelectedIndex = (_menuSelectedIndex + 1) % buttons.Length;
                break;
            case Keys.Enter:
            case Keys.Space:
                int idx = Math.Clamp(_menuSelectedIndex, 0, buttons.Length - 1);
                buttons[idx].OnClick();
                break;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        _keysDown.Remove(e.KeyCode);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _mouseVirtualPos = ScreenToVirtual(e.X, e.Y);

        if (_state != GameState.Playing)
        {
            var buttons = GetActiveMenuButtons();
            for (int i = 0; i < buttons.Length; i++)
            {
                if (ContainsPoint(buttons[i].Bounds, _mouseVirtualPos))
                {
                    _menuSelectedIndex = i;
                    break;
                }
            }
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;

        _mouseVirtualPos = ScreenToVirtual(e.X, e.Y);

        if (_state != GameState.Playing)
        {
            var buttons = GetActiveMenuButtons();
            for (int i = 0; i < buttons.Length; i++)
            {
                if (ContainsPoint(buttons[i].Bounds, _mouseVirtualPos))
                {
                    _menuSelectedIndex = i;
                    buttons[i].OnClick();
                    return;
                }
            }
            return;
        }

        // Clickable HUD upgrade buttons
        for (int i = 0; i < _shopButtonRects.Length; i++)
        {
            if (ContainsPoint(_shopButtonRects[i], _mouseVirtualPos))
            {
                switch (i)
                {
                    case 0: BuyPowerUpgrade(); break;
                    case 1: BuyCannonUpgrade(); break;
                    case 2: BuyMagnetUpgrade(); break;
                    case 3: BuyRepair(); break;
                }
                return;
            }
        }

        _mouseFireHeld = true;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
            _mouseFireHeld = false;
    }

    // --- Direct2D Resource Management ---

    void InitializeDirect2D()
    {
        _d2DFactory = D2D1.D2D1CreateFactory<ID2D1Factory>();
        _dwFactory = DWrite.DWriteCreateFactory<IDWriteFactory>();

        _hudFont = _dwFactory.CreateTextFormat(
            HudFontFamily, null, FontWeight.Bold, DWriteFontStyle.Normal, FontStretch.Normal, 16f, "en-us");
        _smallFont = _dwFactory.CreateTextFormat(
            HudFontFamily, null, FontWeight.SemiBold, DWriteFontStyle.Normal, FontStretch.Normal, 13.5f, "en-us");

        _buttonFont = _dwFactory.CreateTextFormat(
            HudFontFamily, null, FontWeight.Bold, DWriteFontStyle.Normal, FontStretch.Normal, 19f, "en-us");
        _buttonFont.TextAlignment = TextAlignment.Center;
        _buttonFont.ParagraphAlignment = ParagraphAlignment.Center;

        _subtitleFont = _dwFactory.CreateTextFormat(
            HudFontFamily, null, FontWeight.SemiBold, DWriteFontStyle.Normal, FontStretch.Normal, 17f, "en-us");
        _subtitleFont.TextAlignment = TextAlignment.Center;
        _subtitleFont.ParagraphAlignment = ParagraphAlignment.Center;

        _titleFont = _dwFactory.CreateTextFormat(
            HudFontFamily, null, FontWeight.Bold, DWriteFontStyle.Normal, FontStretch.Normal, 54f, "en-us");
        _titleFont.TextAlignment = TextAlignment.Center;
        _titleFont.ParagraphAlignment = ParagraphAlignment.Center;

        CreateDeviceResources();
    }

    void CreateDeviceResources()
    {
        DisposeDeviceResources();

        var rtProps = new RenderTargetProperties { DpiX = 96f, DpiY = 96f };
        var hwndProps = new HwndRenderTargetProperties
        {
            Hwnd = Handle,
            PixelSize = new SizeI(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height)),
            PresentOptions = PresentOptions.None
        };

        _rt = _d2DFactory!.CreateHwndRenderTarget(rtProps, hwndProps);
        _brush = _rt.CreateSolidColorBrush(new Color4(1f, 1f, 1f));
        _sprites = SpriteGenerator.GenerateAll(_rt);
    }

    void DisposeDeviceResources()
    {
        _sprites?.Dispose();
        _sprites = null;
        _brush?.Dispose();
        _brush = null;
        _rt?.Dispose();
        _rt = null;
    }

    void InitStars()
    {
        _stars.Clear();
        for (int i = 0; i < 140; i++)
        {
            float layer = (float)_rng.NextDouble();
            _stars.Add(new StarEntity
            {
                X = (float)_rng.NextDouble() * VirtualWidth,
                Y = (float)_rng.NextDouble() * VirtualHeight,
                Speed = 24f + layer * 130f,
                Size = 1.0f + layer * 1.9f,
                Brightness = 0.25f + layer * 0.72f
            });
        }
    }

    // --- Game Update Loop ---

    void OnGameTick(object? sender, EventArgs e)
    {
        float dt = Math.Min((float)_frameWatch.Elapsed.TotalSeconds, 0.05f);
        _frameWatch.Restart();

        UpdateGame(dt);
        RenderFrame();
    }

    void UpdateGame(float dt)
    {
        if (_state == GameState.Paused) return;

        _elapsedTime += dt;
        if (_statusTimer > 0f) _statusTimer -= dt;
        if (_shakeTime > 0f) _shakeTime -= dt;

        // Scroll background starfield
        float starWrapHeight = _state == GameState.MainMenu ? VirtualHeight : PlayHeight;
        foreach (var s in _stars)
        {
            s.Y += s.Speed * dt;
            if (s.Y > starWrapHeight)
            {
                s.Y = -4f;
                s.X = (float)_rng.NextDouble() * VirtualWidth;
            }
        }

        // Ambient drifting asteroids on the Main Menu
        if (_state == GameState.MainMenu)
        {
            foreach (var a in _asteroids)
            {
                a.Pos += a.Vel * (dt * 0.65f);
                a.Angle += a.Spin * dt;
                if (a.Pos.Y > VirtualHeight + a.Radius + 20f)
                {
                    a.Pos.Y = -a.Radius - 10f;
                    a.Pos.X = a.Radius + (float)_rng.NextDouble() * (VirtualWidth - a.Radius * 2f);
                }
                if (a.Pos.X < a.Radius && a.Vel.X < 0f) a.Vel.X = -a.Vel.X;
                if (a.Pos.X > VirtualWidth - a.Radius && a.Vel.X > 0f) a.Vel.X = -a.Vel.X;
            }
            return;
        }

        // Update particles (still finish fading on Game Over)
        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Pos += p.Vel * dt;
            p.Vel *= MathF.Pow(0.25f, dt);
            p.Life -= dt;
            if (p.Life <= 0f)
                _particles.RemoveAt(i);
        }

        if (_state != GameState.Playing) return;

        // Player movement
        Vector2 move = Vector2.Zero;
        if (_keysDown.Contains(Keys.W) || _keysDown.Contains(Keys.Up)) move.Y -= 1f;
        if (_keysDown.Contains(Keys.S) || _keysDown.Contains(Keys.Down)) move.Y += 1f;
        if (_keysDown.Contains(Keys.A) || _keysDown.Contains(Keys.Left)) move.X -= 1f;
        if (_keysDown.Contains(Keys.D) || _keysDown.Contains(Keys.Right)) move.X += 1f;

        if (move.LengthSquared() > 0f)
            move = Vector2.Normalize(move);

        const float playerSpeed = 420f;
        _playerPos += move * (playerSpeed * dt);
        _playerPos.X = Math.Clamp(_playerPos.X, 30f, VirtualWidth - 30f);
        _playerPos.Y = Math.Clamp(_playerPos.Y, 30f, PlayHeight - 30f);

        float targetBank = move.X * 0.24f;
        _playerBank += (targetBank - _playerBank) * Math.Min(1f, dt * 12f);

        // Shooting
        if (_fireCooldown > 0f) _fireCooldown -= dt;
        if ((_autoFire || _mouseFireHeld || _keysDown.Contains(Keys.Space)) && _fireCooldown <= 0f)
            FireLasers();

        // Update lasers
        for (int i = _lasers.Count - 1; i >= 0; i--)
        {
            var l = _lasers[i];
            l.Pos.Y -= l.Speed * dt;
            if (l.Pos.Y < -30f || CheckLaserHit(l))
                _lasers.RemoveAt(i);
        }

        // Spawn asteroids
        _spawnTimer -= dt;
        if (_spawnTimer <= 0f)
        {
            SpawnAsteroid();
            float baseInterval = MathF.Max(0.28f, 0.85f - _minedCount * 0.011f);
            _spawnTimer = baseInterval * (0.75f + (float)_rng.NextDouble() * 0.5f);
        }

        // Update asteroids
        for (int i = _asteroids.Count - 1; i >= 0; i--)
        {
            var a = _asteroids[i];
            a.Pos += a.Vel * dt;
            a.Angle += a.Spin * dt;
            if (a.HitFlash > 0f) a.HitFlash -= dt;

            if (a.Pos.Y > PlayHeight + a.Radius + 20f)
            {
                _asteroids.RemoveAt(i);
                continue;
            }

            if (a.Pos.X < a.Radius && a.Vel.X < 0f) a.Vel.X = -a.Vel.X;
            if (a.Pos.X > VirtualWidth - a.Radius && a.Vel.X > 0f) a.Vel.X = -a.Vel.X;

            float hitDist = a.Radius + 19f;
            if (Vector2.DistanceSquared(a.Pos, _playerPos) < hitDist * hitDist)
            {
                _hull = Math.Max(0, _hull - 20);
                _shakeTime = 0.28f;
                SpawnExplosion(a.Pos, new Color4(1f, 0.35f, 0.2f), 24);
                _asteroids.RemoveAt(i);
                SetStatus("WARNING: Hull impact! (-20 HP)", 2.2f);

                if (_hull <= 0)
                {
                    SpawnExplosion(_playerPos, new Color4(1f, 0.72f, 0.25f), 42);
                    EnterGameOver();
                    return;
                }
            }
        }

        // Update ore
        float magnetRadius = 75f + _magnetLevel * 70f;
        for (int i = _ores.Count - 1; i >= 0; i--)
        {
            var o = _ores[i];
            o.Angle += 2.2f * dt;

            Vector2 toPlayer = _playerPos - o.Pos;
            float distSq = toPlayer.LengthSquared();

            if (_magnetLevel > 0 && distSq < magnetRadius * magnetRadius && distSq > 1f)
            {
                float pull = 310f + _magnetLevel * 125f;
                o.Vel = Vector2.Lerp(o.Vel, Vector2.Normalize(toPlayer) * pull, Math.Min(1f, dt * 8f));
            }
            else
            {
                o.Vel.X *= MathF.Pow(0.4f, dt);
                o.Vel.Y = MathF.Min(o.Vel.Y + 60f * dt, 98f);
            }

            o.Pos += o.Vel * dt;

            if (o.Pos.Y > PlayHeight + 25f)
            {
                _ores.RemoveAt(i);
                continue;
            }

            if (Vector2.DistanceSquared(o.Pos, _playerPos) < 36f * 36f)
            {
                _credits += o.Value;
                _totalEarned += o.Value;
                SpawnExplosion(o.Pos, OreColor(o.Type), 8);
                _ores.RemoveAt(i);
            }
        }
    }

    void FireLasers()
    {
        _fireCooldown = 0.16f;

        if (_cannonLevel == 1)
        {
            SpawnLaser(_playerPos + new Vector2(0f, -25f));
        }
        else if (_cannonLevel == 2)
        {
            SpawnLaser(_playerPos + new Vector2(-18f, -14f));
            SpawnLaser(_playerPos + new Vector2(18f, -14f));
        }
        else
        {
            SpawnLaser(_playerPos + new Vector2(-20f, -12f));
            SpawnLaser(_playerPos + new Vector2(0f, -27f));
            SpawnLaser(_playerPos + new Vector2(20f, -12f));
        }
    }

    void SpawnLaser(Vector2 pos) => _lasers.Add(new LaserEntity
    {
        Pos = pos,
        Speed = 780f,
        Damage = _laserDamage
    });

    bool CheckLaserHit(LaserEntity l)
    {
        for (int i = _asteroids.Count - 1; i >= 0; i--)
        {
            var a = _asteroids[i];
            float hitR = a.Radius + 7f;
            if (Vector2.DistanceSquared(l.Pos, a.Pos) <= hitR * hitR)
            {
                a.Hp -= l.Damage;
                a.HitFlash = 0.08f;
                SpawnExplosion(l.Pos, OreColor(a.Type), 6);

                if (a.Hp <= 0)
                {
                    _minedCount++;
                    if (a.Type == AsteroidType.Crystal) _shakeTime = 0.14f;
                    SpawnExplosion(a.Pos, OreColor(a.Type), 18);
                    DropOre(a);
                    _asteroids.RemoveAt(i);
                }
                return true;
            }
        }
        return false;
    }

    void SpawnAsteroid()
    {
        int roll = _rng.Next(100);
        AsteroidType type = roll < 56
            ? AsteroidType.Iron
            : roll < 86 ? AsteroidType.Gold : AsteroidType.Crystal;

        float radius = type switch
        {
            AsteroidType.Iron => 22f + (float)_rng.NextDouble() * 8f,
            AsteroidType.Gold => 26f + (float)_rng.NextDouble() * 8f,
            _ => 30f + (float)_rng.NextDouble() * 9f
        };

        int hp = type switch
        {
            AsteroidType.Iron => 2,
            AsteroidType.Gold => 4,
            _ => 7
        };

        float speed = type switch
        {
            AsteroidType.Iron => 105f + (float)_rng.NextDouble() * 65f,
            AsteroidType.Gold => 85f + (float)_rng.NextDouble() * 50f,
            _ => 65f + (float)_rng.NextDouble() * 40f
        };

        _asteroids.Add(new AsteroidEntity
        {
            Pos = new Vector2(radius + (float)_rng.NextDouble() * (VirtualWidth - radius * 2f), -radius - 10f),
            Vel = new Vector2(((float)_rng.NextDouble() - 0.5f) * 65f, speed),
            Radius = radius,
            Angle = (float)(_rng.NextDouble() * Math.Tau),
            Spin = ((float)_rng.NextDouble() - 0.5f) * 2.2f,
            Hp = hp,
            MaxHp = hp,
            Variant = _rng.Next(3),
            Type = type
        });
    }

    void DropOre(AsteroidEntity a)
    {
        int count = a.Type switch
        {
            AsteroidType.Iron => 1,
            AsteroidType.Gold => 2,
            _ => 3
        };

        int value = a.Type switch
        {
            AsteroidType.Iron => 10,
            AsteroidType.Gold => 20,
            _ => 35
        };

        for (int i = 0; i < count; i++)
        {
            float ang = (float)(_rng.NextDouble() * Math.Tau);
            float spd = 30f + (float)_rng.NextDouble() * 60f;
            _ores.Add(new OreEntity
            {
                Pos = a.Pos,
                Vel = new Vector2(MathF.Cos(ang) * spd, MathF.Sin(ang) * spd),
                Angle = ang,
                Value = value,
                Type = a.Type
            });
        }
    }

    void SpawnExplosion(Vector2 origin, Color4 color, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float ang = (float)(_rng.NextDouble() * Math.Tau);
            float spd = 60f + (float)_rng.NextDouble() * 210f;
            float life = 0.25f + (float)_rng.NextDouble() * 0.40f;
            _particles.Add(new ParticleEntity
            {
                Pos = origin,
                Vel = new Vector2(MathF.Cos(ang) * spd, MathF.Sin(ang) * spd),
                Life = life,
                MaxLife = life,
                Size = 2.0f + (float)_rng.NextDouble() * 3.0f,
                Color = color
            });
        }
    }

    static Color4 OreColor(AsteroidType type) => type switch
    {
        AsteroidType.Iron => new Color4(0.55f, 0.88f, 1.00f),
        AsteroidType.Gold => new Color4(1.00f, 0.84f, 0.22f),
        _ => new Color4(0.98f, 0.35f, 1.00f)
    };

    // --- Upgrades ---

    int PowerCost => 40 * _laserDamage;
    int CannonCost => 75 * _cannonLevel;
    int MagnetCost => 50 * (_magnetLevel + 1);
    const int RepairCost = 35;

    void BuyPowerUpgrade()
    {
        if (_credits < PowerCost) { SetStatus($"Need ${PowerCost} for Laser Power!", 1.8f); return; }
        _credits -= PowerCost;
        _laserDamage++;
        SetStatus($"Laser Power upgraded to Lv.{_laserDamage}!", 2.2f);
    }

    void BuyCannonUpgrade()
    {
        if (_cannonLevel >= 3) { SetStatus("Cannons are already MAX level!", 1.8f); return; }
        if (_credits < CannonCost) { SetStatus($"Need ${CannonCost} for Extra Cannon!", 1.8f); return; }
        _credits -= CannonCost;
        _cannonLevel++;
        SetStatus($"Cannons upgraded to Lv.{_cannonLevel}!", 2.2f);
    }

    void BuyMagnetUpgrade()
    {
        if (_magnetLevel >= 4) { SetStatus("Ore Magnet is already MAX level!", 1.8f); return; }
        if (_credits < MagnetCost) { SetStatus($"Need ${MagnetCost} for Ore Magnet!", 1.8f); return; }
        _credits -= MagnetCost;
        _magnetLevel++;
        SetStatus($"Ore Magnet upgraded to Lv.{_magnetLevel}!", 2.2f);
    }

    void BuyRepair()
    {
        if (_hull >= _maxHull) { SetStatus("Hull is already at 100%!", 1.8f); return; }
        if (_credits < RepairCost) { SetStatus($"Need ${RepairCost} to Repair Hull!", 1.8f); return; }
        _credits -= RepairCost;
        _hull = Math.Min(_maxHull, _hull + 30);
        SetStatus("Hull repaired (+30 HP)!", 2.2f);
    }

    void SetStatus(string msg, float seconds)
    {
        _statusMessage = msg;
        _statusTimer = seconds;
    }

    // --- Direct2D Rendering ---

    void RenderFrame()
    {
        if (_rt is null || _brush is null || _sprites is null) return;

        var viewportTransform = GetViewportTransform();

        _rt.BeginDraw();
        _rt.Transform = Matrix3x2.Identity;
        _rt.Clear(new Color4(0.01f, 0.015f, 0.03f)); // Letterbox / pillarbox backdrop

        // Fill virtual canvas space background
        _rt.Transform = viewportTransform;
        _brush.Color = new Color4(0.03f, 0.04f, 0.09f);
        _rt.FillRectangle(new Rect(0f, 0f, VirtualWidth, VirtualHeight), _brush);

        if (_state == GameState.MainMenu)
        {
            DrawMainMenu(viewportTransform);
        }
        else
        {
            DrawGameplayScene(viewportTransform);

            _rt.Transform = viewportTransform;
            DrawHud();

            if (_state == GameState.Paused)
                DrawPauseOverlay();
            else if (_state == GameState.GameOver)
                DrawGameOverOverlay();
        }

        // Mask any sprite overhang outside the 16:9 virtual viewport on ultrawide / tall displays
        DrawLetterboxBars();

        var result = _rt.EndDraw();
        if (result.Code == RecreateTargetHr)
            CreateDeviceResources();
    }

    void DrawStarfield(Matrix3x2 transform)
    {
        _rt!.Transform = transform;
        foreach (var s in _stars)
        {
            float twinkle = 0.78f + 0.22f * MathF.Sin(_elapsedTime * 3.5f + s.X);
            float b = s.Brightness * twinkle;
            _brush!.Color = new Color4(b * 0.85f, b * 0.92f, b);
            _rt.FillEllipse(new Ellipse(new Vector2(s.X, s.Y), s.Size, s.Size), _brush);
        }
    }

    void DrawMainMenu(Matrix3x2 viewportTransform)
    {
        DrawStarfield(viewportTransform);

        // Ambient background asteroids
        foreach (var a in _asteroids)
        {
            float drawSize = a.Radius * 2.55f;
            DrawSprite(_sprites!.GetAsteroid(a.Type, a.Variant), a.Pos, drawSize, drawSize, a.Angle, viewportTransform);
        }

        // Subtle dark vignette over background so menu text pops
        _rt!.Transform = viewportTransform;
        _brush!.Color = new Color4(0.02f, 0.03f, 0.07f, 0.56f);
        _rt.FillRectangle(new Rect(0f, 0f, VirtualWidth, VirtualHeight), _brush);

        // Title & subtitle
        _brush.Color = new Color4(0.35f, 0.92f, 1.00f);
        _rt.DrawText("ASTEROID MINER", _titleFont!, new Rect(0f, 68f, VirtualWidth, 72f), _brush);

        _brush.Color = new Color4(0.75f, 0.84f, 0.95f, 0.9f);
        _rt.DrawText("DEEP SPACE EXTRACTION RIG", _subtitleFont!, new Rect(0f, 134f, VirtualWidth, 30f), _brush);

        // Animated ship showcase in the center
        float bob = MathF.Sin(_elapsedTime * 3.2f) * 7f;
        var shipPos = new Vector2(VirtualWidth * 0.5f, 232f + bob);
        var thruster = ((int)(_elapsedTime * 18f) % 2 == 0) ? _sprites!.ThrusterA : _sprites!.ThrusterB;
        DrawSprite(thruster, shipPos + new Vector2(0f, 44f), 32f, 36f, 0f, viewportTransform);
        DrawSprite(_sprites.Ship, shipPos, 82f, 82f, MathF.Sin(_elapsedTime * 1.6f) * 0.08f, viewportTransform);

        // Ore legend strip using generated sprites
        float legendY = 328f;
        DrawSprite(_sprites.IronOre, new Vector2(442f, legendY), 28f, 28f, _elapsedTime, viewportTransform);
        DrawSprite(_sprites.GoldOre, new Vector2(602f, legendY), 28f, 28f, -_elapsedTime, viewportTransform);
        DrawSprite(_sprites.CrystalOre, new Vector2(768f, legendY), 28f, 28f, _elapsedTime * 1.2f, viewportTransform);

        _rt.Transform = viewportTransform;
        _brush.Color = OreColor(AsteroidType.Iron);
        _rt.DrawText("IRON $10", _smallFont!, new Rect(462f, legendY - 9f, 100f, 22f), _brush);
        _brush.Color = OreColor(AsteroidType.Gold);
        _rt.DrawText("GOLD $20", _smallFont!, new Rect(622f, legendY - 9f, 100f, 22f), _brush);
        _brush.Color = OreColor(AsteroidType.Crystal);
        _rt.DrawText("CRYSTAL $35", _smallFont!, new Rect(788f, legendY - 9f, 120f, 22f), _brush);

        // Interactive menu buttons
        DrawMenuButtons(GetActiveMenuButtons());

        // Controls footer
        _brush.Color = new Color4(0.65f, 0.75f, 0.88f, 0.85f);
        _rt.DrawText(
            "WASD/Arrows: Move  |  Space/Click: Shoot  |  F: Auto-Fire  |  1-4: Upgrades  |  P/Esc: Pause  |  F11: Fullscreen",
            _subtitleFont!,
            new Rect(0f, VirtualHeight - 52f, VirtualWidth, 30f),
            _brush);
    }

    void DrawGameplayScene(Matrix3x2 viewportTransform)
    {
        Matrix3x2 worldTransform = viewportTransform;
        if (_shakeTime > 0f && _state == GameState.Playing)
        {
            float mag = _shakeTime * 22f;
            float ox = ((float)_rng.NextDouble() - 0.5f) * mag;
            float oy = ((float)_rng.NextDouble() - 0.5f) * mag;
            worldTransform = Matrix3x2.CreateTranslation(ox, oy) * viewportTransform;
        }

        DrawStarfield(worldTransform);

        // Magnet tractor field ring
        if (_hull > 0 && _magnetLevel > 0)
        {
            _rt!.Transform = worldTransform;
            float magnetR = 75f + _magnetLevel * 70f;
            float pulse = 0.10f + 0.06f * MathF.Sin(_elapsedTime * 5f);
            _brush!.Color = new Color4(0.25f, 0.85f, 1.0f, pulse);
            _rt.DrawEllipse(new Ellipse(_playerPos, magnetR, magnetR), _brush, 1.5f);
        }

        // Ore sprites
        foreach (var o in _ores)
            DrawSprite(_sprites!.GetOre(o.Type), o.Pos, 28f, 28f, o.Angle, worldTransform);

        // Laser bolts
        foreach (var l in _lasers)
            DrawSprite(_sprites!.LaserBolt, l.Pos, 16f, 32f, 0f, worldTransform);

        // Rotating asteroids & health bars
        foreach (var a in _asteroids)
        {
            float drawSize = a.Radius * 2.55f;
            DrawSprite(_sprites!.GetAsteroid(a.Type, a.Variant), a.Pos, drawSize, drawSize, a.Angle, worldTransform);

            if (a.HitFlash > 0f)
            {
                _rt!.Transform = worldTransform;
                _brush!.Color = new Color4(1f, 1f, 1f, a.HitFlash * 6f);
                _rt.FillEllipse(new Ellipse(a.Pos, a.Radius * 0.9f, a.Radius * 0.9f), _brush);
            }

            if (a.Hp < a.MaxHp)
            {
                _rt!.Transform = worldTransform;
                float barW = a.Radius * 1.5f;
                float barX = a.Pos.X - barW * 0.5f;
                float barY = a.Pos.Y + a.Radius + 6f;
                _brush!.Color = new Color4(0.12f, 0.12f, 0.18f, 0.85f);
                _rt.FillRectangle(new Rect(barX, barY, barW, 5f), _brush);
                _brush.Color = OreColor(a.Type);
                _rt.FillRectangle(new Rect(barX, barY, barW * ((float)a.Hp / a.MaxHp), 5f), _brush);
            }
        }

        // Player ship + animated thruster
        if (_hull > 0)
        {
            var thruster = ((int)(_elapsedTime * 20f) % 2 == 0) ? _sprites!.ThrusterA : _sprites!.ThrusterB;
            Vector2 flameOffset = Vector2.Transform(new Vector2(0f, 31f), Matrix3x2.CreateRotation(_playerBank));
            DrawSprite(thruster, _playerPos + flameOffset, 22f, 24f, _playerBank, worldTransform);
            DrawSprite(_sprites.Ship, _playerPos, 56f, 56f, _playerBank, worldTransform);
        }

        // Particles
        _rt!.Transform = worldTransform;
        foreach (var p in _particles)
        {
            float alpha = Math.Clamp(p.Life / p.MaxLife, 0f, 1f);
            _brush!.Color = new Color4(p.Color.R, p.Color.G, p.Color.B, alpha);
            float r = p.Size * alpha;
            _rt.FillEllipse(new Ellipse(p.Pos, r, r), _brush);
        }
    }

    void DrawSprite(ID2D1Bitmap sprite, Vector2 center, float w, float h, float angle, Matrix3x2 worldTransform)
    {
        var size = sprite.Size;
        _rt!.Transform = Matrix3x2.CreateTranslation(-size.Width * 0.5f, -size.Height * 0.5f)
            * Matrix3x2.CreateScale(w / size.Width, h / size.Height)
            * Matrix3x2.CreateRotation(angle)
            * Matrix3x2.CreateTranslation(center.X, center.Y)
            * worldTransform;

        _rt.DrawBitmap(sprite, 1.0f, BitmapInterpolationMode.NearestNeighbor);
    }

    void DrawHud()
    {
        _brush!.Color = new Color4(0.06f, 0.08f, 0.14f, 0.96f);
        _rt!.FillRectangle(new Rect(0f, PlayHeight, VirtualWidth, HudHeight), _brush);
        _brush.Color = new Color4(0.18f, 0.55f, 0.72f, 0.85f);
        _rt.DrawLine(new Vector2(0f, PlayHeight), new Vector2(VirtualWidth, PlayHeight), _brush, 2f);

        // Hull bar
        const float hullX = 20f;
        float hullY = PlayHeight + 13f;
        const float hullW = 175f;
        _brush.Color = new Color4(0.18f, 0.20f, 0.26f);
        _rt.FillRectangle(new Rect(hullX, hullY, hullW, 20f), _brush);

        float hullPct = (float)_hull / _maxHull;
        _brush.Color = hullPct > 0.4f
            ? new Color4(0.22f, 0.88f, 0.48f)
            : new Color4(0.95f, 0.25f, 0.25f);
        _rt.FillRectangle(new Rect(hullX, hullY, hullW * hullPct, 20f), _brush);

        _brush.Color = new Color4(0.92f, 0.96f, 1f);
        _rt.DrawText($"HULL {_hull}/{_maxHull}", _smallFont!, new Rect(hullX + 10f, hullY + 2f, hullW, 20f), _brush);

        // Stats
        _brush.Color = new Color4(1.0f, 0.88f, 0.30f);
        _rt.DrawText($"CREDITS: ${_credits}", _hudFont!, new Rect(215f, hullY, 175f, 22f), _brush);

        _brush.Color = new Color4(0.75f, 0.88f, 1.0f);
        _rt.DrawText($"MINED: {_minedCount}", _hudFont!, new Rect(390f, hullY, 130f, 22f), _brush);

        _brush.Color = _autoFire ? new Color4(0.30f, 1.0f, 0.55f) : new Color4(0.55f, 0.60f, 0.70f);
        _rt.DrawText($"[F] AUTO: {(_autoFire ? "ON" : "OFF")}", _smallFont!, new Rect(515f, hullY + 2f, 125f, 20f), _brush);

        // Status line
        _brush.Color = new Color4(0.78f, 0.86f, 0.95f, 0.9f);
        string status = _statusTimer > 0f
            ? _statusMessage
            : "Mine: Iron (Gray) | Gold (Yellow) | Crystal (Magenta) | [P/Esc] Pause | [F11] Fullscreen";
        _rt.DrawText(status, _smallFont!, new Rect(20f, PlayHeight + 55f, VirtualWidth - 40f, 22f), _brush);

        // Upgrade buttons
        (string Label, bool CanAfford, bool IsMax)[] upgrades =
        [
            ($"[1] Power Lv.{_laserDamage} ${PowerCost}", _credits >= PowerCost, false),
            (_cannonLevel >= 3 ? "[2] Cannons MAX" : $"[2] Guns Lv.{_cannonLevel} ${CannonCost}", _credits >= CannonCost, _cannonLevel >= 3),
            (_magnetLevel >= 4 ? "[3] Magnet MAX" : $"[3] Magnet Lv.{_magnetLevel} ${MagnetCost}", _credits >= MagnetCost, _magnetLevel >= 4),
            ($"[4] Repair ${RepairCost}", _credits >= RepairCost && _hull < _maxHull, _hull >= _maxHull)
        ];

        const float btnW = 148f;
        const float gap = 10f;
        float startX = VirtualWidth - (upgrades.Length * btnW + (upgrades.Length - 1) * gap) - 20f;
        float btnY = PlayHeight + 9f;

        for (int i = 0; i < upgrades.Length; i++)
        {
            var rect = new Rect(startX + i * (btnW + gap), btnY, btnW, 36f);
            _shopButtonRects[i] = rect;

            var (label, canAfford, isMax) = upgrades[i];
            bool hovered = _state == GameState.Playing && ContainsPoint(rect, _mouseVirtualPos);

            _brush.Color = isMax
                ? new Color4(0.14f, 0.18f, 0.24f)
                : canAfford
                    ? hovered ? new Color4(0.16f, 0.46f, 0.36f) : new Color4(0.10f, 0.34f, 0.28f)
                    : new Color4(0.12f, 0.14f, 0.20f);
            _rt.FillRectangle(rect, _brush);

            _brush.Color = isMax
                ? new Color4(0.35f, 0.42f, 0.52f)
                : canAfford ? new Color4(0.32f, 0.96f, 0.66f) : new Color4(0.28f, 0.34f, 0.44f);
            _rt.DrawRectangle(rect, _brush, hovered ? 2.2f : 1.5f);

            _brush.Color = canAfford && !isMax
                ? new Color4(0.95f, 1.0f, 0.98f)
                : new Color4(0.60f, 0.66f, 0.75f);
            _rt.DrawText(label, _smallFont!, new Rect(rect.X + 8f, rect.Y + 9f, rect.Width - 12f, 20f), _brush);
        }
    }

    void DrawPauseOverlay()
    {
        _brush!.Color = new Color4(0.01f, 0.02f, 0.05f, 0.74f);
        _rt!.FillRectangle(new Rect(0f, 0f, VirtualWidth, VirtualHeight), _brush);

        // Panel frame
        var panel = new Rect((VirtualWidth - 420f) * 0.5f, 130f, 420f, 455f);
        _brush.Color = new Color4(0.06f, 0.08f, 0.14f, 0.94f);
        _rt.FillRectangle(panel, _brush);
        _brush.Color = new Color4(0.24f, 0.70f, 0.88f, 0.9f);
        _rt.DrawRectangle(panel, _brush, 2f);

        _brush.Color = new Color4(0.45f, 0.92f, 1.0f);
        _rt.DrawText("PAUSED", _titleFont!, new Rect(0f, 152f, VirtualWidth, 64f), _brush);

        DrawMenuButtons(GetActiveMenuButtons());
    }

    void DrawGameOverOverlay()
    {
        _brush!.Color = new Color4(0.01f, 0.01f, 0.04f, 0.78f);
        _rt!.FillRectangle(new Rect(0f, 0f, VirtualWidth, VirtualHeight), _brush);

        _brush.Color = new Color4(1f, 0.32f, 0.32f);
        _rt.DrawText("SHIP DESTROYED", _titleFont!, new Rect(0f, 140f, VirtualWidth, 70f), _brush);

        string summary =
            $"Asteroids Mined: {_minedCount}    |    Total Earned: ${_totalEarned}\n" +
            $"Laser Power: Lv.{_laserDamage}    |    Cannons: Lv.{_cannonLevel}    |    Magnet: Lv.{_magnetLevel}";

        _brush.Color = new Color4(0.92f, 0.96f, 1f);
        _rt.DrawText(summary, _subtitleFont!, new Rect(0f, 232f, VirtualWidth, 72f), _brush);

        DrawMenuButtons(GetActiveMenuButtons());
    }

    void DrawMenuButtons(MenuButton[] buttons)
    {
        for (int i = 0; i < buttons.Length; i++)
        {
            var btn = buttons[i];
            bool selected = i == _menuSelectedIndex;

            _brush!.Color = selected
                ? new Color4(0.14f, 0.36f, 0.48f, 0.95f)
                : new Color4(0.08f, 0.11f, 0.19f, 0.92f);
            _rt!.FillRectangle(btn.Bounds, _brush);

            _brush.Color = selected
                ? new Color4(0.38f, 0.95f, 1.00f)
                : new Color4(0.28f, 0.38f, 0.52f);
            _rt.DrawRectangle(btn.Bounds, _brush, selected ? 2.5f : 1.5f);

            _brush.Color = selected
                ? new Color4(1f, 1f, 1f)
                : new Color4(0.78f, 0.86f, 0.95f);
            string label = selected ? $"> {btn.Label} <" : btn.Label;
            _rt.DrawText(label, _buttonFont!, btn.Bounds, _brush);
        }
    }

    void DrawLetterboxBars()
    {
        _rt!.Transform = Matrix3x2.Identity;
        float cw = ClientSize.Width;
        float ch = ClientSize.Height;
        float viewW = VirtualWidth * _viewScale;
        float viewH = VirtualHeight * _viewScale;

        _brush!.Color = new Color4(0.01f, 0.015f, 0.03f);
        if (_viewOffsetX > 0.5f)
        {
            _rt.FillRectangle(new Rect(0f, 0f, _viewOffsetX, ch), _brush);
            _rt.FillRectangle(new Rect(_viewOffsetX + viewW, 0f, cw - (_viewOffsetX + viewW), ch), _brush);
        }
        if (_viewOffsetY > 0.5f)
        {
            _rt.FillRectangle(new Rect(0f, 0f, cw, _viewOffsetY), _brush);
            _rt.FillRectangle(new Rect(0f, _viewOffsetY + viewH, cw, ch - (_viewOffsetY + viewH)), _brush);
        }

        // Subtle viewport frame if letterboxed/pillarboxed
        if (_viewOffsetX > 0.5f || _viewOffsetY > 0.5f)
        {
            _brush.Color = new Color4(0.16f, 0.32f, 0.45f, 0.65f);
            _rt.DrawRectangle(new Rect(_viewOffsetX, _viewOffsetY, viewW, viewH), _brush, 1.5f);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            DisposeDeviceResources();
            _hudFont?.Dispose();
            _smallFont?.Dispose();
            _buttonFont?.Dispose();
            _subtitleFont?.Dispose();
            _titleFont?.Dispose();
            _dwFactory?.Dispose();
            _d2DFactory?.Dispose();
        }
        base.Dispose(disposing);
    }
}