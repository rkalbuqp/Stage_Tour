// Aba "Controle": troca os botoes das cores do modo "Controle: clássico".
// Lê o controle real via XInput ou DualSense HID, cria um controle virtual de Xbox 360 (ViGEmBus)
// com os botões trocados e esconde o controle real do jogo (HidHide).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;

namespace StageTourRemap
{
    enum PadBtn { LT, LB, RB, RT, A, B, X, Y, DUp, DDown, DLeft, DRight, Back, Start, L3, R3 }

    static class XInput
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct State { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [StructLayout(LayoutKind.Sequential)]
        public struct Vibration { public ushort Left, Right; }

        [DllImport("xinput1_4.dll", EntryPoint = "#100")] public static extern uint GetStateEx(uint index, out State s);
        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")] public static extern uint SetState(uint index, ref Vibration v);
        [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint ms);
    }

    class ControllerPanel : UserControl
    {
        // Bindings de FiveLaneGamepad em Gamepad.Controller.Default (PC / Controle: clássico).
        // O amarelo usa buttonWest (Lane3Alt) para permitir acordes com o direcional esquerdo.
        // LT/LB/X/RB/RT pertencem ao esquema separado Gamepad.Controller.Shoulders.
        static readonly string[] ColorNames = { "Verde", "Vermelho", "Amarelo", "Azul", "Laranja" };
        static readonly Color[] ColorValues = { Color.FromArgb(40, 170, 60), Color.FromArgb(210, 40, 40), Color.FromArgb(225, 190, 0), Color.FromArgb(40, 110, 220), Color.FromArgb(240, 130, 20) };
        static readonly PadBtn[] GameButtons = { PadBtn.DLeft, PadBtn.DUp, PadBtn.X, PadBtn.Y, PadBtn.B };

        static readonly PadBtn[] PresetGame = (PadBtn[])GameButtons.Clone();
        static readonly PadBtn[] PresetFactory = { PadBtn.LT, PadBtn.LB, PadBtn.RB, PadBtn.RT, PadBtn.A };

        // Botões que já são cores no jogo: quando usados num remap, o original é desligado.
        // Gatilhos/ombros também acionam Power no esquema clássico: não repassar ao usá-los nas cores.
        static readonly HashSet<PadBtn> FretOriginals = new HashSet<PadBtn> { PadBtn.LT, PadBtn.LB, PadBtn.RB, PadBtn.RT, PadBtn.X, PadBtn.Y, PadBtn.B, PadBtn.DUp, PadBtn.DDown, PadBtn.DLeft, PadBtn.DRight };

        const string HidHideCli = @"C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideCLI.exe";

        readonly string configPath;
        readonly ComboBox[] combos = new ComboBox[5];
        readonly Panel[] lights = new Panel[5];
        CheckBox chkEnabled, chkBoth, chkArena;
        volatile bool onlyArena = true;
        readonly GameStateWatcher watcher = new GameStateWatcher();
        Label lblStatus;
        System.Windows.Forms.Timer uiTimer;

        volatile PadBtn[] colorMap = (PadBtn[])PresetFactory.Clone();
        volatile bool sendBoth = true;
        volatile bool[] colorPressed = new bool[5];
        volatile string loopStatus = "";
        bool loading;

        Thread worker;
        volatile bool running;

        public ControllerPanel()
        {
            configPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "controle.ini");
            Dock = DockStyle.Fill;
            Padding = new Padding(10);

            var title = new Label
            {
                Text = "Escolha qual botão do seu controle toca cada cor (modo \"Controle: clássico\").",
                AutoSize = false, Height = 36, Dock = DockStyle.Top
            };

            var table = new TableLayoutPanel { Dock = DockStyle.Top, Height = 5 * 36 + 4, ColumnCount = 3, RowCount = 5 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 5; i++)
            {
                table.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
                lights[i] = new Panel { Width = 22, Height = 22, BackColor = Dim(ColorValues[i]), Margin = new Padding(2, 6, 2, 2), BorderStyle = BorderStyle.FixedSingle };
                var lbl = new Label { Text = ColorNames[i], AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = ColorValues[i], Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
                var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Margin = new Padding(2, 5, 2, 2) };
                foreach (PadBtn b in Enum.GetValues(typeof(PadBtn))) cb.Items.Add(new BtnItem(b));
                int idx = i;
                cb.SelectedIndexChanged += (s, e) => { if (!loading) OnMapChanged(); };
                combos[i] = cb;
                table.Controls.Add(lights[i], 0, i);
                table.Controls.Add(lbl, 1, i);
                table.Controls.Add(cb, 2, i);
            }

            var presets = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(0, 6, 0, 0) };
            var bFactory = new Button { Text = "Padrão de fábrica (PS2)", Width = 190, Height = 30 };
            bFactory.Click += (s, e) => ApplyPreset(PresetFactory);
            var bGame = new Button { Text = "Original do jogo", Width = 150, Height = 30 };
            bGame.Click += (s, e) => ApplyPreset(PresetGame);
            presets.Controls.Add(bFactory);
            presets.Controls.Add(bGame);

            var presetInfo = new Label
            {
                Dock = DockStyle.Top, Height = 40, ForeColor = SystemColors.GrayText,
                Text = "Fábrica: verde LT, vermelho LB, amarelo RB, azul RT, laranja A.\nNo DualSense: verde L2, vermelho L1, amarelo R1, azul R2, laranja ✕."
            };

            chkEnabled = new CheckBox { Text = "Remap do controle ativado", AutoSize = true, Dock = DockStyle.Top, Height = 26 };
            chkArena = new CheckBox { Text = "Trocar os botões só durante a música (menus ficam com os botões originais)", AutoSize = true, Dock = DockStyle.Top, Height = 26, Checked = true };
            chkArena.CheckedChanged += (s, e) => { onlyArena = chkArena.Checked; mapVersion++; if (!loading) Save(); };
            chkBoth = new CheckBox { Text = "Botões como A/B/Y continuam funcionando nos menus (envia os dois)", AutoSize = true, Dock = DockStyle.Top, Height = 26, Checked = true };
            chkEnabled.CheckedChanged += (s, e) => { if (loading) return; if (chkEnabled.Checked) Start(); else Stop(); Save(); };
            chkBoth.CheckedChanged += (s, e) => { sendBoth = chkBoth.Checked; if (!loading) Save(); };

            lblStatus = new Label { Dock = DockStyle.Fill, AutoSize = false, Padding = new Padding(0, 6, 0, 0) };

            // ordem reversa por causa do Dock=Top
            Controls.Add(lblStatus);
            Controls.Add(chkBoth);
            Controls.Add(chkArena);
            Controls.Add(chkEnabled);
            Controls.Add(presetInfo);
            Controls.Add(presets);
            Controls.Add(table);
            Controls.Add(title);

            LoadConfig();

            uiTimer = new System.Windows.Forms.Timer { Interval = 50 };
            uiTimer.Tick += (s, e) =>
            {
                var p = colorPressed;
                for (int i = 0; i < 5; i++) lights[i].BackColor = (running && p[i]) ? ColorValues[i] : Dim(ColorValues[i]);
                lblStatus.Text = running ? loopStatus + "\n\n" + ArenaText() : (loopStatus.StartsWith("Erro") || loopStatus.StartsWith("ViGEmBus") ? loopStatus : "Remap do controle desligado. O controle funciona normalmente no jogo.");
            };
            uiTimer.Start();
        }

        string ArenaText()
        {
            if (!onlyArena) return "Botões trocados o tempo todo (menus inclusive).";
            if (!watcher.LogFound) return "Não achei o log do jogo; os botões ficam originais. Desmarque \"só durante a música\" para forçar.";
            return watcher.InArena ? "▶ Na música: cores trocadas." : "■ Nos menus: botões originais (A confirma normalmente).";
        }

        static Color Dim(Color c) { return Color.FromArgb(c.R / 4 + 30, c.G / 4 + 30, c.B / 4 + 30); }

        class BtnItem
        {
            public readonly PadBtn B;
            public BtnItem(PadBtn b) { B = b; }
            public override string ToString() { return Label(B); }
        }

        public static string Label(PadBtn b)
        {
            switch (b)
            {
                case PadBtn.LT: return "LT  (L2)";
                case PadBtn.LB: return "LB  (L1)";
                case PadBtn.RB: return "RB  (R1)";
                case PadBtn.RT: return "RT  (R2)";
                case PadBtn.A: return "A  (✕)";
                case PadBtn.B: return "B  (○)";
                case PadBtn.X: return "X  (□)";
                case PadBtn.Y: return "Y  (△)";
                case PadBtn.DUp: return "D-pad cima";
                case PadBtn.DDown: return "D-pad baixo";
                case PadBtn.DLeft: return "D-pad esquerda";
                case PadBtn.DRight: return "D-pad direita";
                case PadBtn.Back: return "Back / View  (Create)";
                case PadBtn.Start: return "Start / Menu  (Options)";
                case PadBtn.L3: return "L3 (apertar analógico esq.)";
                case PadBtn.R3: return "R3 (apertar analógico dir.)";
            }
            return b.ToString();
        }

        void ApplyPreset(PadBtn[] p)
        {
            loading = true;
            for (int i = 0; i < 5; i++) combos[i].SelectedIndex = (int)p[i];
            loading = false;
            OnMapChanged();
        }

        void OnMapChanged()
        {
            var m = new PadBtn[5];
            for (int i = 0; i < 5; i++) m[i] = ((BtnItem)combos[i].SelectedItem).B;
            colorMap = m;
            Save();
        }

        // ---------- leitura / escrita de botões no formato XInput ----------
        static ushort Bit(PadBtn b)
        {
            switch (b)
            {
                case PadBtn.DUp: return 0x0001; case PadBtn.DDown: return 0x0002;
                case PadBtn.DLeft: return 0x0004; case PadBtn.DRight: return 0x0008;
                case PadBtn.Start: return 0x0010; case PadBtn.Back: return 0x0020;
                case PadBtn.L3: return 0x0040; case PadBtn.R3: return 0x0080;
                case PadBtn.LB: return 0x0100; case PadBtn.RB: return 0x0200;
                case PadBtn.A: return 0x1000; case PadBtn.B: return 0x2000;
                case PadBtn.X: return 0x4000; case PadBtn.Y: return 0x8000;
            }
            return 0;
        }

        const byte TriggerThreshold = 60;

        static bool IsDown(PadBtn b, ref XInput.State s)
        {
            if (b == PadBtn.LT) return s.LT > TriggerThreshold;
            if (b == PadBtn.RT) return s.RT > TriggerThreshold;
            return (s.Buttons & Bit(b)) != 0;
        }

        static void Clear(PadBtn b, ref XInput.State s)
        {
            if (b == PadBtn.LT) s.LT = 0; else if (b == PadBtn.RT) s.RT = 0; else s.Buttons &= (ushort)~Bit(b);
        }

        static void Press(PadBtn b, ref XInput.State s)
        {
            if (b == PadBtn.LT) s.LT = 255; else if (b == PadBtn.RT) s.RT = 255; else s.Buttons |= Bit(b);
        }

        XInput.State Transform(XInput.State input)
        {
            var map = colorMap;
            bool both = sendBoth;
            var output = input;

            // 1) desliga os botões físicos usados em remaps (quando necessário)
            for (int i = 0; i < 5; i++)
            {
                PadBtn src = map[i];
                if (src == GameButtons[i]) continue;
                if (!both || FretOriginals.Contains(src)) Clear(src, ref output);
            }
            // 2) cores que não usam mais o botão original: desliga o original,
            //    a não ser que outro remap o use.
            for (int i = 0; i < 5; i++)
            {
                PadBtn target = GameButtons[i];
                if (map[i] != target && Array.IndexOf(map, target) < 0 && FretOriginals.Contains(target) && target != PadBtn.X)
                    Clear(target, ref output);
            }
            // 3) aperta o botão do jogo de cada cor
            for (int i = 0; i < 5; i++)
            {
                if (IsDown(map[i], ref input)) Press(GameButtons[i], ref output);
            }
            return output;
        }

        void UpdateLights(XInput.State input)
        {
            var map = colorMap;
            var pressed = new bool[5];
            for (int i = 0; i < 5; i++) pressed[i] = IsDown(map[i], ref input);
            colorPressed = pressed;
        }

        // ---------- HidHide ----------
        static string RunHidHide(string args)
        {
            if (!File.Exists(HidHideCli)) return null;
            try
            {
                var psi = new ProcessStartInfo(HidHideCli, args)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(10000);
                    return p.ExitCode == 0 ? o : null;
                }
            }
            catch { return null; }
        }

        // Controles físicos (interfaces XInput e HID de jogo) que devem ser escondidos do jogo.
        static List<string> FindPhysicalPads()
        {
            var list = new List<string>();
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT PNPDeviceID, PNPClass, Present FROM Win32_PnPEntity WHERE PNPClass='XnaComposite' OR PNPClass='XboxComposite'"))
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        var id = mo["PNPDeviceID"] as string;
                        if (id != null) list.Add(id);
                    }
            }
            catch { }
            string json = RunHidHide("--dev-gaming");
            if (json != null)
            {
                // extrai "deviceInstancePath" de dispositivos com "gamingDevice" : true
                int pos = 0;
                while (true)
                {
                    int g = json.IndexOf("\"gamingDevice\" : true", pos, StringComparison.Ordinal);
                    if (g < 0) break;
                    int k = json.IndexOf("\"deviceInstancePath\" : \"", g, StringComparison.Ordinal);
                    if (k < 0) break;
                    k += "\"deviceInstancePath\" : \"".Length;
                    int end = json.IndexOf('"', k);
                    list.Add(json.Substring(k, end - k).Replace("\\\\", "\\"));
                    pos = end;
                }
            }
            return list;
        }

        // ---------- loop ----------
        public void Start()
        {
            if (running) return;
            running = true;
            loopStatus = "Iniciando...";
            worker = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "PadRemap" };
            worker.Start();
        }

        public void Stop()
        {
            running = false;
            if (worker != null) { worker.Join(15000); worker = null; }
        }

        void Loop()
        {
            ViGEmClient client = null;
            IXbox360Controller pad = null;
            bool cloaked = false;
            DualSense dualSense = null;
            string hideWarning = "";
            XInput.timeBeginPeriod(1);
            try
            {
                if (!File.Exists(HidHideCli))
                {
                    hideWarning = "HidHide ausente: o jogo pode receber comandos duplicados.";
                }
                else
                {
                    var devs = FindPhysicalPads();
                    var sb = new StringBuilder("--app-reg \"" + Application.ExecutablePath + "\"");
                    foreach (var d in devs) sb.Append(" --dev-hide \"" + d + "\"");
                    sb.Append(" --cloak-on");
                    cloaked = RunHidHide(sb.ToString()) != null;
                    if (!cloaked) hideWarning = "HidHide falhou: o jogo pode receber comandos duplicados. Verifique a instalação do driver.";
                }

                try { client = new ViGEmClient(); }
                catch (Exception ex) { loopStatus = "ViGEmBus não encontrado (" + ex.Message + "). Instale o ViGEmBus."; running = false; return; }
                pad = client.CreateXbox360Controller();
                pad.AutoSubmitReport = false;
                pad.Connect();
                Thread.Sleep(300);
                int virtualIndex = -1;
                try { virtualIndex = pad.UserIndex; } catch { }

                uint physIndex = uint.MaxValue;
                pad.FeedbackReceived += (s, e) =>
                {
                    if (physIndex == uint.MaxValue) return;
                    var v = new XInput.Vibration { Left = (ushort)(e.LargeMotor * 257), Right = (ushort)(e.SmallMotor * 257) };
                    XInput.SetState(physIndex, ref v);
                };

                uint lastPacket = uint.MaxValue;
                bool lastRemapNow = false;
                var last = new XInput.State();
                bool first = true;
                int scan = 0;
                while (running)
                {
                    if (dualSense != null && !dualSense.IsConnected)
                    {
                        dualSense.Dispose(); dualSense = null; first = true;
                        colorPressed = new bool[5];
                        pad.ResetReport(); pad.SubmitReport();
                    }
                    // procura o controle físico (qualquer índice que não seja o virtual)
                    if (dualSense == null && (physIndex == uint.MaxValue || (scan++ % 500) == 0))
                    {
                        dualSense = DualSense.Open();
                        uint found = uint.MaxValue;
                        for (uint i = 0; dualSense == null && i < 4; i++)
                        {
                            if (i == virtualIndex) continue;
                            XInput.State t;
                            if (XInput.GetStateEx(i, out t) == 0) { found = i; break; }
                        }
                        if (found != physIndex) { physIndex = found; first = true; }
                        if (physIndex == uint.MaxValue && dualSense == null)
                        {
                            loopStatus = DualSense.LastError + "\nSe estiver oculto no HidHide, permita este executável.";
                            colorPressed = new bool[5];
                            Thread.Sleep(200);
                            continue;
                        }
                        first = true;
                        loopStatus = "Remap do controle LIGADO. " + (dualSense != null ? "DualSense (PS5) HID" : "Controle real #" + (physIndex + 1)) + " → controle virtual #" + (virtualIndex + 1) +
                            (cloaked ? ". Ocultação do controle real ativada." : ".") + "\n" + hideWarning;
                    }

                    XInput.State s;
                    if (dualSense != null)
                    {
                        if (!dualSense.TryGetState(out s))
                        {
                            loopStatus = "DualSense aberto, aguardando dados HID...\n" + hideWarning;
                            Thread.Sleep(5); continue;
                        }
                        loopStatus = "DualSense (PS5): recebendo comandos HID → Xbox virtual.\n" + hideWarning;
                    }
                    else if (XInput.GetStateEx(physIndex, out s) != 0)
                    {
                        physIndex = uint.MaxValue; first = true;
                        pad.ResetReport(); pad.SubmitReport();
                        continue;
                    }
                    bool remapNow = !onlyArena || watcher.InArena;
                    if (first || s.Packet != lastPacket || mapVersion != appliedVersion || remapNow != lastRemapNow)
                    {
                        appliedVersion = mapVersion;
                        lastPacket = s.Packet;
                        lastRemapNow = remapNow;
                        XInput.State o;
                        if (remapNow)
                        {
                            UpdateLights(s);
                            o = Transform(s);
                        }
                        else
                        {
                            colorPressed = new bool[5];
                            o = s;
                        }
                        if (first || o.Buttons != last.Buttons || o.LT != last.LT || o.RT != last.RT || o.LX != last.LX || o.LY != last.LY || o.RX != last.RX || o.RY != last.RY)
                        {
                            pad.SetButtonsFull((ushort)(o.Buttons & ~0x0400 | (s.Buttons & 0x0400)));
                            pad.SetSliderValue(Nefarius.ViGEm.Client.Targets.Xbox360.Xbox360Slider.LeftTrigger, o.LT);
                            pad.SetSliderValue(Nefarius.ViGEm.Client.Targets.Xbox360.Xbox360Slider.RightTrigger, o.RT);
                            pad.SetAxisValue(Nefarius.ViGEm.Client.Targets.Xbox360.Xbox360Axis.LeftThumbX, o.LX);
                            pad.SetAxisValue(Nefarius.ViGEm.Client.Targets.Xbox360.Xbox360Axis.LeftThumbY, o.LY);
                            pad.SetAxisValue(Nefarius.ViGEm.Client.Targets.Xbox360.Xbox360Axis.RightThumbX, o.RX);
                            pad.SetAxisValue(Nefarius.ViGEm.Client.Targets.Xbox360.Xbox360Axis.RightThumbY, o.RY);
                            pad.SubmitReport();
                            last = o;
                            first = false;
                        }
                    }
                    Thread.Sleep(1);
                }
            }
            catch (Exception ex)
            {
                loopStatus = "Erro no remap do controle: " + ex.Message;
                running = false;
            }
            finally
            {
                if (dualSense != null) dualSense.Dispose();
                try { if (pad != null) pad.Disconnect(); } catch { }
                try { if (client != null) client.Dispose(); } catch { }
                if (cloaked) RunHidHide("--cloak-off");
                colorPressed = new bool[5];
                XInput.timeEndPeriod(1);
                if (!running) BeginInvokeSafe(() => { loading = true; chkEnabled.Checked = false; loading = false; });
            }
        }

        volatile int mapVersion, appliedVersion;

        void BeginInvokeSafe(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        // ---------- config ----------
        void LoadConfig()
        {
            loading = true;
            var map = (PadBtn[])PresetFactory.Clone();
            bool enabled = false, both = true, arena = true;
            if (File.Exists(configPath))
            {
                foreach (var raw in File.ReadAllLines(configPath, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (line.StartsWith("#") || eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                    try
                    {
                        int ci = Array.FindIndex(ColorNames, n => n.ToLowerInvariant() == k);
                        if (ci >= 0) map[ci] = (PadBtn)Enum.Parse(typeof(PadBtn), v, true);
                        else if (k == "ativado") enabled = v == "1";
                        else if (k == "enviar_os_dois") both = v != "0";
                        else if (k == "so_na_musica") arena = v != "0";
                    }
                    catch { }
                }
            }
            for (int i = 0; i < 5; i++) combos[i].SelectedIndex = (int)map[i];
            colorMap = map;
            chkBoth.Checked = both; sendBoth = both; chkArena.Checked = arena; onlyArena = arena;
            chkEnabled.Checked = enabled;
            loading = false;
            if (enabled) Start();
            else if (File.Exists(HidHideCli)) ThreadPool.QueueUserWorkItem(_ => RunHidHide("--cloak-off")); // garante que o controle real não fique escondido
        }

        void Save()
        {
            mapVersion++;
            var sb = new StringBuilder();
            sb.AppendLine("# Cores do Stage Tour (Controle: clássico) -> botão do seu controle");
            sb.AppendLine("# Botões: LT LB RB RT A B X Y DUp DDown DLeft DRight Back Start L3 R3");
            var m = colorMap;
            for (int i = 0; i < 5; i++) sb.AppendLine(ColorNames[i] + "=" + m[i]);
            sb.AppendLine("ativado=" + (chkEnabled.Checked ? "1" : "0"));
            sb.AppendLine("enviar_os_dois=" + (chkBoth.Checked ? "1" : "0"));
            sb.AppendLine("so_na_musica=" + (chkArena.Checked ? "1" : "0"));
            try { File.WriteAllText(configPath, sb.ToString(), Encoding.UTF8); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { Stop(); watcher.Dispose(); if (uiTimer != null) uiTimer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}

namespace StageTourRemap
{
    // Lê o Player.log do jogo para saber se você está tocando uma música (arena) ou nos menus.
    class GameStateWatcher : IDisposable
    {
        static readonly string[] OnMarkers = { "GameplayManager] Initializing gameplay", "[GameplayManager] StartActivityCheck", "GameplayManager.InitializeGameplayRoutine finished" };
        static readonly string[] OffMarkers = { "[GameplayManager] EndActivityCheck", "Starting the UnloadVenueRoutine", "CampaignState.UnloadTourRoutine" };

        readonly string logPath;
        readonly System.Threading.Timer timer;
        long pos;
        string partial = "";
        volatile bool inArena, logFound;
        readonly object gate = new object();

        public bool InArena { get { return inArena; } }
        public bool LogFound { get { return logFound; } }

        public GameStateWatcher()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            logPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(local), "LocalLow", "RedOctane Games", "Stage Tour", "Player.log");
            timer = new System.Threading.Timer(_ => Poll(), null, 0, 150);
        }

        void Poll()
        {
            if (!System.Threading.Monitor.TryEnter(gate)) return;
            try
            {
                var fi = new System.IO.FileInfo(logPath);
                if (!fi.Exists) { logFound = false; inArena = false; return; }
                logFound = true;
                using (var fs = new System.IO.FileStream(logPath, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete))
                {
                    if (fs.Length < pos) { pos = 0; partial = ""; inArena = false; } // jogo reiniciado: log novo
                    if (fs.Length == pos) return;
                    fs.Seek(pos, System.IO.SeekOrigin.Begin);
                    var buf = new byte[fs.Length - pos];
                    int n = fs.Read(buf, 0, buf.Length);
                    pos += n;
                    string text = partial + System.Text.Encoding.UTF8.GetString(buf, 0, n);
                    int lastNl = text.LastIndexOf('\n');
                    if (lastNl < 0) { partial = text; return; }
                    partial = text.Substring(lastNl + 1);
                    foreach (var line in text.Substring(0, lastNl).Split('\n'))
                    {
                        foreach (var m in OnMarkers) if (line.Contains(m)) { inArena = true; break; }
                        foreach (var m in OffMarkers) if (line.Contains(m)) { inArena = false; break; }
                    }
                }
            }
            catch { }
            finally { System.Threading.Monitor.Exit(gate); }
        }

        public void Dispose() { timer.Dispose(); }
    }
}
