using System.Reflection;
using Amber.Audio.OpenAL;
using Amber.Common;
using Amber.Renderer.OpenGL;
using Amber.Serialization;
using Amberstar.Frontend;
using Amberstar.Frontend.Scripting;
using Silk.NET.Core.Contexts;
using Silk.NET.Input;
using Silk.NET.Input.Glfw;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Silk.NET.Windowing.Glfw;
using MousePosition = System.Numerics.Vector2;
using Renderer = Ambermoon.Renderer.OpenGL.Renderer;
using WindowDimension = Silk.NET.Maths.Vector2D<int>;

namespace Amberstar
{
	class GameWindow(CommandLineOptions options, string id = "MainWindow") : IContextProvider, IScenarioScriptHost
    {
        string gameVersion = "Amberstar.net";
        Renderer? renderer;
        IWindow? window;
        IKeyboard? keyboard = null;
        IMouse? mouse = null;
        ICursor? cursor = null;
        Game.Game? game = null;
        bool closed = false;
        ScenarioScript? scenarioScript = null;
        readonly HashSet<Game.Key> scriptHeldKeys = [];
        List<GameVersion> versions = [];
        int? selectedVersionIndex = null;
        AudioOutput? audioOutput = null;
        Configuration? configuration = null;
        // the next rendered frame is saved as a screenshot
        bool screenshotRequested = false;
        string? screenshotName = null;
        // With the aspect ratio 4:3 the game is rendered into a frame buffer with a multiple of its size which is
        // scaled to the view area with linear filtering. Otherwise some pixel rows would be higher than others.
        uint frameBuffer = 0;
        uint frameBufferColor = 0;
        uint frameBufferDepth = 0;
        int frameBufferWidth = 0;
        int frameBufferHeight = 0;

        public string Identifier { get; } = id;
        public int ExitCode { get; private set; } = 0;
        public IGLContext? GLContext => window?.GLContext;
        public int Width { get; private set; }
        public int Height { get; private set; }

        void SetupInput(IInputContext inputContext)
        {
            keyboard = inputContext.Keyboards.FirstOrDefault(k => k.IsConnected);

            if (keyboard != null)
            {
                keyboard.KeyDown += Keyboard_KeyDown;
                keyboard.KeyUp += Keyboard_KeyUp;
                keyboard.KeyChar += Keyboard_KeyChar;
            }

            mouse = inputContext.Mice.FirstOrDefault(m => m.IsConnected);

            if (mouse != null)
            {
                cursor = mouse.Cursor;
                // The system cursor is only hidden inside the window (the game draws its own cursor),
                // so the mouse can leave the window like in Ambermoon.net.
                cursor.CursorMode = CursorMode.Hidden;
                mouse.MouseDown += Mouse_MouseDown;
                mouse.MouseUp += Mouse_MouseUp;
                mouse.MouseMove += Mouse_MouseMove;
                mouse.Scroll += Mouse_Scroll;
            }
        }

		MousePosition WindowToVirtualScreen(MousePosition position)
        {
            var (x, y) = GetViewArea(Width, Height).ToVirtual(position.X, position.Y);

            return new MousePosition(x, y);
		}

        Position VirtualScreenToWindow(Position position)
        {
            var (x, y) = GetViewArea(Width, Height).FromVirtual(position.X, position.Y);

            return new Position(MathUtil.Round(x), MathUtil.Round(y));
        }

        List<Game.Key> QueryPressedKeys()
        {
            var keys = keyboard?.SupportedKeys?.Where(key => keyboard.IsKeyPressed(key)).Select(InputConverter.Convert).Where(key => key != Game.Key.Invalid).ToList() ?? [];
            keys.AddRange(scriptHeldKeys);
            return keys;
        }

        void SetMousePosition(Position position)
        {
            if (mouse != null)
            {
                position = VirtualScreenToWindow(position);
                mouse.Position = new(position.X, position.Y);
            }
        }

        void Keyboard_KeyChar(IKeyboard keyboard, char keyChar)
        {
			game?.KeyChar(keyChar, InputConverter.GetModifiers(keyboard));
		}

        void Keyboard_KeyDown(IKeyboard keyboard, Key key, int value)
        {
            // print or Ctrl+P saves a screenshot like in Ambermoon.net
            if (key == Key.PrintScreen ||
                (key == Key.P && (keyboard.IsKeyPressed(Key.ControlLeft) || keyboard.IsKeyPressed(Key.ControlRight))))
            {
                screenshotRequested = true;
                return;
            }

            game?.KeyDown(InputConverter.Convert(key), InputConverter.GetModifiers(keyboard));
		}

        void Keyboard_KeyUp(IKeyboard keyboard, Key key, int value)
        {
			game?.KeyUp(InputConverter.Convert(key), InputConverter.GetModifiers(keyboard));
		}

        void Mouse_MouseDown(IMouse mouse, MouseButton button)
        {
            game?.MouseDown
            (
                InputConverter.ConvertMousePosition(WindowToVirtualScreen(mouse.Position)),
                InputConverter.ConvertMouseButtons(button),
                InputConverter.GetModifiers(keyboard!)
            );
        }

        void Mouse_MouseUp(IMouse mouse, MouseButton button)
        {
			game?.MouseUp
			(
				InputConverter.ConvertMousePosition(WindowToVirtualScreen(mouse.Position)),
				InputConverter.ConvertMouseButtons(button),
				InputConverter.GetModifiers(keyboard!)
			);
		}

        void Mouse_MouseMove(IMouse mouse, MousePosition position)
        {
			game?.MouseMove
			(
				InputConverter.ConvertMousePosition(WindowToVirtualScreen(mouse.Position)),
				InputConverter.GetMouseButtons(mouse)
			);
		}

        void Mouse_Scroll(IMouse mouse, ScrollWheel wheelDelta)
        {
			game?.MouseWheel
			(
				InputConverter.ConvertMousePosition(WindowToVirtualScreen(mouse.Position)),
                wheelDelta.X, wheelDelta.Y,
				InputConverter.GetMouseButtons(mouse)
			);
		}

        static void WritePNG(string filename, byte[] rgbData, Size imageSize, bool alpha, bool upsideDown)
        {
            if (File.Exists(filename))
                filename += Guid.NewGuid().ToString();

            filename += ".png";

            int bpp = alpha ? 4 : 3;
            var writer = new DataWriter();

            void WriteChunk(string name, Action<DataWriter>? dataWriter)
            {
                var internalDataWriter = new DataWriter();
                dataWriter?.Invoke(internalDataWriter);
                var data = internalDataWriter.ToArray();

                writer.Write((uint)data.Length);
                writer.WriteWithoutLength(name);
                writer.Write(data);
                var crc = new PngCrc();
                uint headerCrc = crc.Calculate(new byte[] { (byte)name[0], (byte)name[1], (byte)name[2], (byte)name[3] });
                writer.Write(crc.Calculate(headerCrc, data));
            }

            // Header
            writer.Write(0x89);
            writer.Write(0x50);
            writer.Write(0x4E);
            writer.Write(0x47);
            writer.Write(0x0D);
            writer.Write(0x0A);
            writer.Write(0x1A);
            writer.Write(0x0A);

            // IHDR chunk
            WriteChunk("IHDR", writer =>
            {
                writer.Write((uint)imageSize.Width);
                writer.Write((uint)imageSize.Height);
                writer.Write(8); // 8 bits per color
                writer.Write((byte)(alpha ? 6 : 2)); // With alpha (RGBA) or color only (RGB)
                writer.Write(0); // Deflate compression
                writer.Write(0); // Default filtering
                writer.Write(0); // No interlace
            });

            WriteChunk("IDAT", writer =>
            {
                byte[] dataWithFilterBytes = new byte[rgbData.Length + imageSize.Height];
                for (int y = 0; y < imageSize.Height; ++y)
                {
                    int i = upsideDown ? imageSize.Height - y - 1 : y;
                    System.Buffer.BlockCopy(rgbData, y * imageSize.Width * bpp, dataWithFilterBytes, 1 + i + i * imageSize.Width * bpp, imageSize.Width * bpp);
                }
                // Note: Data is initialized with 0 bytes so the filter bytes are already 0.
                using var uncompressedStream = new MemoryStream(dataWithFilterBytes);
                using var compressedStream = new MemoryStream();
                var compressStream = new System.IO.Compression.DeflateStream(compressedStream, System.IO.Compression.CompressionLevel.Optimal, true);
                uncompressedStream.CopyTo(compressStream);
                compressStream.Close();

                // Zlib header
                writer.Write(0x78); // 32k window deflate method
                writer.Write(0xDA); // Best compression, no dict and header is multiple of 31

                uint Adler32()
                {
                    uint s1 = 1;
                    uint s2 = 0;

                    for (int n = 0; n < dataWithFilterBytes.Length; ++n)
                    {
                        s1 = (s1 + dataWithFilterBytes[n]) % 65521;
                        s2 = (s2 + s1) % 65521;
                    }

                    return (s2 << 16) | s1;
                }

                // Compressed data
                writer.Write(compressedStream.ToArray());

                // Checksum
                writer.Write(Adler32());
            });

            // IEND chunk
            WriteChunk("IEND", null);

            using var file = File.Create(filename);
            writer.CopyTo(file);
        }

        // the sizes of the images in windowIcon.raw (RGBA, one after another)
        static readonly int[] windowIconSizes = [16, 32, 48, 64];

        void SetWindowIcon()
        {
            // GLFW reports an error on macOS (icon of the app bundle) and Wayland (icon of the desktop file)
            if (window!.Native?.Win32 == null && window.Native?.X11 == null)
                return;

            using var stream = typeof(GameWindow).Assembly.GetManifestResourceStream("windowIcon.raw")
                ?? throw new FileNotFoundException("The window icon is missing.");
            var icons = new Silk.NET.Core.RawImage[windowIconSizes.Length];

            for (int i = 0; i < icons.Length; i++)
            {
                int size = windowIconSizes[i];
                var data = new byte[size * size * 4];
                stream.ReadExactly(data);
                icons[i] = new(size, size, data);
            }

            window.SetWindowIcon(icons);
        }

        void Window_Load()
        {
            if (window!.Native?.Glfw is null)
            {
                Console.WriteLine("WARNING: The current window is not a GLFW window." + Environment.NewLine +
                                  "         Other window systems may be not fully supported!");
            }

            SetWindowIcon();

            window.MakeCurrent();

            // Setup input
            SetupInput(window.CreateInput());

            var platform = Window.GetWindowPlatform(false);

            window.Monitor = platform!.GetMainMonitor();
            window.Size = new WindowDimension(320 * 4, 200 * 4);

            var gl = GL.GetApi(GLContext);
            gl.Viewport(new System.Drawing.Size(window.FramebufferSize.X, window.FramebufferSize.Y));
            gl.ClearColor(System.Drawing.Color.Black);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            GLContext!.SwapBuffers();

            window.Center();

            renderer = new(this, new Size(Width, Height), new Size(320, 200));
            UpdateViewport();

            if (options.ScriptPath != null)
                scenarioScript = ScenarioScript.FromFile(options.ScriptPath);

            var dataPath = options.DataPath ?? scenarioScript?.DataPath;
            // A given data folder and scenario scripts don't use the packed game versions.
            versions = dataPath == null && scenarioScript == null ? GameVersionArchive.FindVersions() : [];

            var randomSeed = options.RandomSeed ?? scenarioScript?.RandomSeed;

            if (randomSeed != null)
                Game.Game.SetRandomSeed(randomSeed.Value);

            audioOutput = new AudioOutput();
            configuration = new Configuration
            {
                // scenario scripts start in the game
                ShowIntro = scenarioScript == null,
                ShowMainMenu = scenarioScript == null
            };

            // Scenario scripts must not use or change the settings of the player.
            if (scenarioScript == null)
            {
                var monitorSize = GetMonitorSize();

                if (monitorSize != null)
                {
                    configuration.Resolutions = Game.Resolution.ForMonitor(monitorSize.Value.X, monitorSize.Value.Y);
                    configuration.Resolution = Game.Resolution.GetDefaultIndex(configuration.Resolutions, monitorSize.Value.Y);
                }

                configuration.Load(SettingsPath);
                // the window sizes of the loaded aspect ratio
                UpdateResolutions();
                ApplyWindowSettings();
            }

            if (versions.Count == 0)
            {
                dataPath = GameSetup.FindDataPath(dataPath)
                    ?? throw new DirectoryNotFoundException("Game data not found. Use '--data <path>' or the environment variable " + GameSetup.DataPathEnvironmentVariable + ".");

                game = GameSetup.CreateGame(renderer, dataPath, audioOutput, configuration, QueryPressedKeys, SetMousePosition);
                SetupGame(SaveFolders.GetSavegamePath());
            }
            else
            {
                CreateGame(0, versions.Count > 1);
            }

            StartCheatInputTask();
        }

        // next to the executable or in the user data without write permissions there
        static readonly SaveFolders SaveFolders = new();

        static string SettingsPath => SaveFolders.SettingsPath;

        bool IsWayland => window!.Native?.Wayland != null;

        /// <summary>
        /// The size of the monitor in the unit of the window size.
        ///
        /// With Wayland the window size is scaled by the desktop (e.g. 200%), but GLFW gives the size of the monitor in
        /// pixels. The scale of the frame buffer is not known before the window is shown, so the one of the monitor is
        /// used (rounded up for fractional scales, so the window always fits).
        /// </summary>
        unsafe WindowDimension? GetMonitorSize()
        {
            var size = window!.Monitor?.Bounds.Size;

            if (size == null || !IsWayland)
                return size;

            var glfw = Silk.NET.GLFW.GlfwProvider.GLFW.Value;
            glfw.GetMonitorContentScale(glfw.GetPrimaryMonitor(), out float scaleX, out float scaleY);

            return scaleX < 1.0f || scaleY < 1.0f ? size : new WindowDimension((int)(size.Value.X / scaleX), (int)(size.Value.Y / scaleY));
        }

        /// <summary>
        /// Applies the resolution and the window mode of the settings.
        /// </summary>
        void ApplyWindowSettings()
        {
            var bounds = window!.Monitor?.Bounds;

            switch (configuration!.WindowMode)
            {
                case Game.WindowMode.Native:
                // Wayland windows can't be moved over the whole monitor, but the native mode is a fullscreen window there
                case Game.WindowMode.BorderlessWindow when IsWayland:
                    window.WindowState = WindowState.Fullscreen;
                    break;
                case Game.WindowMode.BorderlessWindow:
                    window.WindowState = WindowState.Normal;
                    window.WindowBorder = WindowBorder.Hidden;

                    if (bounds != null)
                    {
                        window.Position = bounds.Value.Origin;
                        window.Size = bounds.Value.Size;
                    }
                    break;
                default:
                {
                    window.WindowState = WindowState.Normal;
                    window.WindowBorder = WindowBorder.Fixed;

                    var resolution = configuration.Resolutions[configuration.Resolution];
                    window.Size = new WindowDimension(resolution.Width, resolution.Height);
                    window.Center();
                    break;
                }
            }

            UpdateViewport();
        }

        /// <summary>
        /// The window sizes depend on the aspect ratio. The chosen one keeps its index.
        /// </summary>
        void UpdateResolutions()
        {
            var monitorSize = GetMonitorSize();
            var aspectRatio = configuration!.AspectRatio;

            configuration.Resolutions = monitorSize == null
                ? Game.Resolution.GetDefaults(aspectRatio)
                : Game.Resolution.ForMonitor(monitorSize.Value.X, monitorSize.Value.Y, aspectRatio);
            configuration.Resolution = Math.Clamp(configuration.Resolution, 0, configuration.Resolutions.Length - 1);
        }

        Game.AspectRatio CurrentAspectRatio => configuration?.AspectRatio ?? Game.AspectRatio.Wide;

        ViewArea GetViewArea(int width, int height) => ViewArea.Calculate(width, height, CurrentAspectRatio);

        void ConfigurationChanged()
        {
            UpdateResolutions();
            ApplyWindowSettings();

            if (scenarioScript == null)
                configuration!.Save(SettingsPath);
        }

        void SetupGame(string savegamePath)
        {
            game!.QuitRequested += window!.Close;
            game.ConfigurationChanged += ConfigurationChanged;
            game.SavegamePath = savegamePath;
        }

        /// <summary>
        /// Creates the game for one of the packed game versions. The version selector is shown first if wanted.
        /// </summary>
        void CreateGame(int versionIndex, bool selectVersion)
        {
            var version = versions[versionIndex];
            var versionSelection = selectVersion
                ? new Game.Screens.VersionSelection([.. versions.Select(version => version.Name)], versionIndex, index => selectedVersionIndex = index)
                : null;

            game = GameSetup.CreateGame(renderer!, version.LoadFiles(), audioOutput!, configuration!, QueryPressedKeys, SetMousePosition, versionSelection);
            SetupGame(SaveFolders.GetSavegamePath(version.Id));
        }

        /// <summary>
        /// Another version was chosen in the version selector. The game and the renderer are
        /// created again for its data.
        /// </summary>
        void SwitchVersion(int versionIndex)
        {
            game!.Dispose();
            game = null;
            renderer!.Dispose();
            renderer = new(this, new Size(Width, Height), new Size(320, 200));
            UpdateViewport();
            CreateGame(versionIndex, false);
        }

        void StartCheatInputTask()
        {
            Cheats.Init();

            Task.Run(() =>
            {
                while (!closed)
                {
                    // null means the input was closed (e.g. no console), then there are no more commands
                    var command = Console.ReadLine();

                    if (command == null)
                        break;

                    Cheats.EnqueueCommand(command);
                }
            });
        }

        void Window_Render(double delta)
        {
            if (window != null && window.WindowState != WindowState.Minimized)
            {
				var gl = GL.GetApi(GLContext);

                if (frameBuffer != 0)
                    gl.BindFramebuffer(FramebufferTarget.Framebuffer, frameBuffer);

				gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

				game?.Render(delta);
				renderer?.Render();

                if (frameBuffer != 0)
                    ShowFrameBuffer(gl);

                if (screenshotRequested)
                {
                    screenshotRequested = false;
                    TakeScreenshot(gl, screenshotName);
                    screenshotName = null;
                }

                window.SwapBuffers();
            }
        }

        /// <summary>
        /// Saves the game area of the rendered frame (without the black bars) as a PNG file to the folder Screenshots.
        /// </summary>
        void TakeScreenshot(GL gl, string? fileName = null)
        {
            var area = GetViewArea(window!.FramebufferSize.X, window.FramebufferSize.Y);

            if (area.Width <= 0 || area.Height <= 0)
                return;

            var pixels = new byte[area.Width * area.Height * 4];
            gl.ReadBuffer(ReadBufferMode.Back);
            gl.PixelStore(PixelStoreParameter.PackAlignment, 1);
            gl.ReadPixels<byte>(area.X, area.Y, (uint)area.Width, (uint)area.Height, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);

            // encoding takes a moment, so the game continues meanwhile
            Task.Run(() =>
            {
                try
                {
                    var folder = SaveFolders.ScreenshotFolder;
                    Directory.CreateDirectory(folder);
                    var name = fileName ?? $"Screenshot_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}";
                    var path = Path.Combine(folder, name + ".png");

                    for (int i = 2; File.Exists(path); i++)
                        path = Path.Combine(folder, $"{name}_{i}.png");

                    File.WriteAllBytes(path, PngWriter.Encode(area.Width, area.Height, pixels, true));
                    Console.WriteLine($"Screenshot saved to '{path}'.");
                }
                catch (Exception exception)
                {
                    Console.WriteLine($"Failed to save the screenshot: {exception.Message}");
                }
            });
        }

        void Window_Update(double delta)
        {
            if (selectedVersionIndex != null)
            {
                SwitchVersion(selectedVersionIndex.Value);
                selectedVersionIndex = null;
            }

            if (game != null)
            {
                Cheats.HandleQueuedCommands(game);

                if (scenarioScript != null)
                {
                    scenarioScript.Update(game, this, delta);

                    if (scenarioScript.Finished)
                    {
                        Console.WriteLine(scenarioScript.Summary);
                        ExitCode = scenarioScript.Failures == 0 ? 0 : 1;
                        scenarioScript = null;
                    }
                }

                game.Update(delta);
            }
        }

        void Window_Resize(WindowDimension size)
        {
            if (size.X != Width || size.Y != Height)
            {
                Width = size.X;
                Height = size.Y;
                window!.Size = new WindowDimension(Width, Height);
                EnsureWindowOnMonitor();

                UpdateViewport();
            }
        }

        void Window_FramebufferResize(WindowDimension size)
        {
            UpdateViewport();
        }

        /// <summary>
        /// The game keeps its aspect ratio. The cleared rest of the window are black bars.
        /// </summary>
        void UpdateViewport()
        {
            if (renderer == null)
                return;

            var area = GetViewArea(window!.FramebufferSize.X, window.FramebufferSize.Y);
            var gl = GL.GetApi(GLContext);

            if (UseFrameBuffer && area.Width > 0 && area.Height > 0)
            {
                // the smallest multiple of the game size which covers the view area
                int factor = Math.Max(1, (int)Math.Ceiling(Math.Max(area.Width / 320.0, area.Height / 200.0)));

                CreateFrameBuffer(gl, 320 * factor, 200 * factor);
                // the renderer draws into the whole frame buffer
                renderer.Resize(new Size(frameBufferWidth, frameBufferHeight));
            }
            else
            {
                DeleteFrameBuffer(gl);
                renderer.Resize(new Size(area.Width, area.Height));
                gl.Viewport(area.X, area.Y, (uint)area.Width, (uint)area.Height);
            }
        }

        bool UseFrameBuffer
        {
            get
            {
#if GLES
                // OpenGL ES 2 can't blit frame buffers, the game is just stretched.
                return false;
#else
                return CurrentAspectRatio == Game.AspectRatio.Classic;
#endif
            }
        }

        void CreateFrameBuffer(GL gl, int width, int height)
        {
            if (frameBuffer != 0 && frameBufferWidth == width && frameBufferHeight == height)
                return;

            DeleteFrameBuffer(gl);

            frameBuffer = gl.GenFramebuffer();
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, frameBuffer);

            frameBufferColor = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, frameBufferColor);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Rgba8, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, frameBufferColor);

            // the 3D maps need the depth
            frameBufferDepth = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, frameBufferDepth);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, frameBufferDepth);

            bool complete = gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) == GLEnum.FramebufferComplete;

            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

            if (!complete)
            {
                // the game is just stretched then
                Console.WriteLine("The frame buffer for the aspect ratio 4:3 could not be created.");
                DeleteFrameBuffer(gl);
                return;
            }

            frameBufferWidth = width;
            frameBufferHeight = height;
        }

        void DeleteFrameBuffer(GL gl)
        {
            if (frameBuffer == 0)
                return;

            gl.DeleteFramebuffer(frameBuffer);
            gl.DeleteRenderbuffer(frameBufferColor);
            gl.DeleteRenderbuffer(frameBufferDepth);
            frameBuffer = frameBufferColor = frameBufferDepth = 0;
            frameBufferWidth = frameBufferHeight = 0;
        }

        /// <summary>
        /// Scales the frame buffer to the view area of the window (the rest are black bars).
        /// </summary>
        void ShowFrameBuffer(GL gl)
        {
            var area = GetViewArea(window!.FramebufferSize.X, window.FramebufferSize.Y);

            gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, frameBuffer);
            gl.BlitFramebuffer(0, 0, frameBufferWidth, frameBufferHeight, area.X, area.Y, area.X + area.Width, area.Y + area.Height,
                ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Linear);
            gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);
        }

        void Window_StateChanged(WindowState state)
        {
            /*if (state == WindowState.Minimized)
                Game?.PauseGame();
            else
                Game?.ResumeGame();*/
        }

        void Window_Move(WindowDimension position)
        {

        }

        void WindowMoved()
        {

        }

        void EnsureWindowOnMonitor()
        {
            var bounds = window!.Monitor?.Bounds;
            WindowDimension upperLeft = bounds?.Origin ?? new WindowDimension(0, 0);
            int? newX = null;
            int? newY = null;

            if (window.Position.X - window.BorderSize.Origin.X < upperLeft.X)
            {
                newX = upperLeft.X + window.BorderSize.Origin.X;
            }
            else if (bounds != null && window.Position.X >= upperLeft.X + bounds.Value.Size.X)
            {
                newX = Math.Max(upperLeft.X + window.BorderSize.Origin.X, upperLeft.X + bounds.Value.Size.X - window.Size.X - window.BorderSize.Origin.X - window.BorderSize.Size.X);
            }

            if (window.Position.Y - window.BorderSize.Origin.Y < upperLeft.Y)
            {
                newY = upperLeft.Y + window.BorderSize.Origin.Y;
            }
            else if (bounds != null && window.Position.Y >= upperLeft.Y + bounds.Value.Size.Y)
            {
                newY = Math.Max(upperLeft.Y + window.BorderSize.Origin.Y, upperLeft.Y + bounds.Value.Size.Y - window.Size.Y - window.BorderSize.Origin.Y - window.BorderSize.Size.Y);
            }

            if (newX != null || newY != null)
            {
                window.Position = new WindowDimension(newX ?? window.Position.X, newY ?? window.Position.Y);
            }
        }

        void IScenarioScriptHost.SetKeyHeld(Game.Key key, bool held)
        {
            if (held)
                scriptHeldKeys.Add(key);
            else
                scriptHeldKeys.Remove(key);
        }

        void IScenarioScriptHost.Exit() => window?.Close();

        void IScenarioScriptHost.Screenshot(string name)
        {
            screenshotName = name;
            screenshotRequested = true;
        }

        public void Run()
        {
            try
            {
                Width = 6 * 320;
                Height = 6 * 200;

#if GLES
                var api = new GraphicsAPI
                    (ContextAPI.OpenGLES, ContextProfile.Compatability, ContextFlags.Default, new APIVersion(2, 0));
#else
                // macOS only offers OpenGL 3 and newer (needed by the shaders) with a forward compatible core profile
                var api = OperatingSystem.IsMacOS()
                    ? new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3))
                    : GraphicsAPI.Default;
#endif
                var version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
                gameVersion = $"Amberstar.net v{version.Major}.{version.Minor}.{version.Build}";
                var videoMode = new VideoMode(60);
                var options = new WindowOptions(true, new WindowDimension(100, 100),
                    new WindowDimension(Width, Height), 60.0, 120.0, api, gameVersion,
                    WindowState.Normal, WindowBorder.Fixed, true, false, videoMode, 24);
                options.WindowClass = "Amberstar.net";

                GlfwWindowing.RegisterPlatform();
                GlfwInput.RegisterPlatform();
                GlfwWindowing.Use();
                window = (IWindow)Silk.NET.Windowing.Window.GetView(new ViewOptions(options));
                window.Title = options.Title;
                window.Size = options.Size;
                window.WindowBorder = options.WindowBorder;
                window.Load += Window_Load;
                window.Render += Window_Render;
                window.Update += Window_Update;
                window.Resize += Window_Resize;
                window.FramebufferResize += Window_FramebufferResize;
                window.Move += Window_Move;
                window.StateChanged += Window_StateChanged;
                window.Run();
            }
            finally
            {
                closed = true;
                // OpenAL Soft aborts the process on exit if the device is still open.
                // Dispose alone would wait forever for the playback, only Stop cancels it.
                audioOutput?.Stop();
                audioOutput?.Dispose();
                audioOutput = null;
            }
        }
    }
}
