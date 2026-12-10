// Remapeador de teclas externo para Stage Tour.
// Nao modifica nenhum arquivo do jogo: usa um hook de teclado de baixo nivel do Windows
// e reenvia a tecla escolhida (via SendInput com scan code) enquanto o jogo esta em foco.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Stage Tour - Remapeador de Teclas")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace StageTourRemap
{
    static class Native
    {
        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_SYSKEYDOWN = 0x0104, WM_SYSKEYUP = 0x0105;
        public const int LLKHF_INJECTED = 0x10;
        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_EXTENDEDKEY = 0x1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_SCANCODE = 0x8;

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public InputUnion u; }

        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc fn, IntPtr hMod, uint threadId);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint mapType);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    }

    class Mapping
    {
        public Keys From { get; set; }
        public Keys To { get; set; } // Keys.None = bloquear a tecla
        public string Origem { get { return KeyName(From); } }
        public string Destino { get { return To == Keys.None ? "(bloqueada)" : KeyName(To); } }
        public static string KeyName(Keys k) { return k.ToString(); }
    }

    class MainForm : Form
    {
        const string GameProcess = "StageTour";
        static readonly IntPtr MagicTag = new IntPtr(0x5354524D); // marca os eventos enviados por nos

        readonly BindingList<Mapping> mappings = new BindingList<Mapping>();
        readonly Dictionary<Keys, Keys> active = new Dictionary<Keys, Keys>(); // tecla fisica pressionada -> destino enviado
        readonly string configPath;
        Native.LowLevelKeyboardProc proc;
        IntPtr hook = IntPtr.Zero;

        DataGridView grid;
        CheckBox chkEnabled, chkOnlyGame;
        Label lblStatus;
        Timer statusTimer;

        // captura de teclas
        Action<Keys> captureCallback;

        IntPtr lastHwnd = IntPtr.Zero; bool lastHwndIsGame;

        Keys toggleKey = Keys.F12;
        ControllerPanel padPanel;
        bool loading;

        public MainForm()
        {
            configPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "remap.ini");
            Text = "Stage Tour - Remapeador de Teclas";
            Width = 560; Height = 600;
            MinimumSize = new Size(460, 420);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AutoGenerateColumns = false, ReadOnly = true,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                RowHeadersVisible = false, BackgroundColor = SystemColors.Window,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Tecla que você aperta", DataPropertyName = "Origem" });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Vira no jogo", DataPropertyName = "Destino" });
            grid.DataSource = mappings;
            grid.CellDoubleClick += (s, e) => EditSelected();

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 170, FlowDirection = FlowDirection.TopDown, Padding = new Padding(6) };
            buttons.Controls.Add(MakeButton("Adicionar remap", (s, e) => AddMapping()));
            buttons.Controls.Add(MakeButton("Editar selecionado", (s, e) => EditSelected()));
            buttons.Controls.Add(MakeButton("Bloquear uma tecla", (s, e) => AddBlock()));
            buttons.Controls.Add(MakeButton("Remover selecionado", (s, e) => RemoveSelected()));
            buttons.Controls.Add(MakeButton("Limpar tudo", (s, e) =>
            {
                if (MessageBox.Show(this, "Remover todos os remaps?", Text, MessageBoxButtons.YesNo) == DialogResult.Yes) { mappings.Clear(); Save(); }
            }));
            buttons.Controls.Add(new Label { Height = 12, Width = 150 });
            buttons.Controls.Add(MakeButton("Abrir o jogo", (s, e) => LaunchGame()));
            buttons.Controls.Add(MakeButton("Tecla liga/desliga...", (s, e) => ChooseToggleKey()));

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 78, Padding = new Padding(8, 4, 8, 4) };
            chkEnabled = new CheckBox { Text = "Remap ativado", Checked = true, AutoSize = true, Location = new Point(8, 6) };
            chkOnlyGame = new CheckBox { Text = "Só quando o Stage Tour estiver em foco", Checked = true, AutoSize = true, Location = new Point(140, 6) };
            lblStatus = new Label { AutoSize = false, Location = new Point(8, 32), Size = new Size(480, 40), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            chkEnabled.CheckedChanged += (s, e) => { if (!chkEnabled.Checked) ReleaseAll(); UpdateStatus(); };
            chkOnlyGame.CheckedChanged += (s, e) => { if (!loading) Save(); UpdateStatus(); };
            bottom.Controls.AddRange(new Control[] { chkEnabled, chkOnlyGame, lblStatus });

            var tabs = new TabControl { Dock = DockStyle.Fill };
            var tabKeys = new TabPage("Teclado");
            tabKeys.Controls.Add(grid);
            tabKeys.Controls.Add(buttons);
            tabKeys.Controls.Add(bottom);
            var tabPad = new TabPage("Controle (cores)");
            padPanel = new ControllerPanel();
            tabPad.Controls.Add(padPanel);
            tabs.TabPages.Add(tabPad);
            tabs.TabPages.Add(tabKeys);
            Controls.Add(tabs);

            loading = true; LoadConfig(); loading = false;

            proc = HookProc;
            hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero)
                MessageBox.Show("Não foi possível instalar o hook de teclado (erro " + Marshal.GetLastWin32Error() + ").", Text);

            statusTimer = new Timer { Interval = 1000 };
            statusTimer.Tick += (s, e) => UpdateStatus();
            statusTimer.Start();
            UpdateStatus();
        }

        Button MakeButton(string text, EventHandler click)
        {
            var b = new Button { Text = text, Width = 152, Height = 32 };
            b.Click += click;
            return b;
        }

        // ---------- hook ----------
        IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var info = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                int msg = wParam.ToInt32();
                bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
                bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
                Keys key = (Keys)info.vkCode;

                // ignora o que nos mesmos enviamos
                if (info.dwExtraInfo == MagicTag) return Native.CallNextHookEx(hook, nCode, wParam, lParam);

                // modo de captura (janela "aperte uma tecla")
                if (captureCallback != null)
                {
                    if (down)
                    {
                        var cb = captureCallback; captureCallback = null;
                        BeginInvoke(cb, key);
                    }
                    return (IntPtr)1;
                }

                bool injected = (info.flags & Native.LLKHF_INJECTED) != 0;

                // tecla liga/desliga
                if (!injected && down && key == toggleKey)
                {
                    BeginInvoke(new Action(() => { chkEnabled.Checked = !chkEnabled.Checked; System.Media.SystemSounds.Beep.Play(); }));
                    return (IntPtr)1;
                }
                if (!injected && up && key == toggleKey) return (IntPtr)1;

                // soltar sempre o que foi apertado com remap, mesmo se o foco mudou
                Keys sent;
                if (up && active.TryGetValue(key, out sent))
                {
                    active.Remove(key);
                    if (sent != Keys.None) Send(sent, false);
                    return (IntPtr)1;
                }

                if (down && chkEnabledState && (!onlyGameState || IsGameForeground()))
                {
                    foreach (var m in mappingsSnapshot)
                    {
                        if (m.From == key)
                        {
                            active[key] = m.To;
                            if (m.To != Keys.None) Send(m.To, true);
                            return (IntPtr)1;
                        }
                    }
                }
            }
            return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        }

        // copias lidas pelo hook (evita tocar nos controles da UI dentro do hook)
        volatile bool chkEnabledState = true, onlyGameState = true;
        Mapping[] mappingsSnapshot = new Mapping[0];

        void RefreshSnapshot()
        {
            var arr = new Mapping[mappings.Count];
            mappings.CopyTo(arr, 0);
            mappingsSnapshot = arr;
        }

        bool IsGameForeground()
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == lastHwnd) return lastHwndIsGame;
            lastHwnd = h;
            lastHwndIsGame = false;
            try
            {
                uint pid; Native.GetWindowThreadProcessId(h, out pid);
                using (var p = Process.GetProcessById((int)pid))
                    lastHwndIsGame = string.Equals(p.ProcessName, GameProcess, StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            return lastHwndIsGame;
        }

        static bool IsExtended(Keys k)
        {
            switch (k)
            {
                case Keys.Up: case Keys.Down: case Keys.Left: case Keys.Right:
                case Keys.Insert: case Keys.Delete: case Keys.Home: case Keys.End:
                case Keys.PageUp: case Keys.PageDown: case Keys.RControlKey: case Keys.RMenu:
                case Keys.Divide: case Keys.NumLock: case Keys.LWin: case Keys.RWin: case Keys.Apps:
                case Keys.PrintScreen:
                    return true;
            }
            return false;
        }

        static void Send(Keys k, bool down)
        {
            uint vk = (uint)k;
            ushort scan = (ushort)(Native.MapVirtualKey(vk, 0) & 0xFF);
            uint flags = down ? 0u : Native.KEYEVENTF_KEYUP;
            if (scan != 0) flags |= Native.KEYEVENTF_SCANCODE;
            if (IsExtended(k)) flags |= Native.KEYEVENTF_EXTENDEDKEY;
            var input = new Native.INPUT { type = Native.INPUT_KEYBOARD };
            input.u.ki = new Native.KEYBDINPUT { wVk = (ushort)vk, wScan = scan, dwFlags = flags, dwExtraInfo = MagicTag };
            Native.SendInput(1, new[] { input }, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        void ReleaseAll()
        {
            foreach (var kv in active) if (kv.Value != Keys.None) Send(kv.Value, false);
            active.Clear();
        }

        // ---------- UI ----------
        Keys? CaptureKey(string prompt)
        {
            Keys? result = null;
            using (var dlg = new Form
            {
                Text = "Aperte uma tecla", Width = 360, Height = 150, FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false
            })
            {
                var lbl = new Label { Text = prompt + "\n\n(feche esta janela para cancelar)", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
                dlg.Controls.Add(lbl);
                dlg.Shown += (s, e) =>
                {
                    captureCallback = k => { result = k; dlg.DialogResult = DialogResult.OK; dlg.Close(); };
                };
                dlg.FormClosed += (s, e) => captureCallback = null;
                dlg.ShowDialog(this);
            }
            return result;
        }

        void AddMapping()
        {
            var from = CaptureKey("Aperte a tecla que VOCÊ quer usar...");
            if (from == null) return;
            var to = CaptureKey("Agora aperte a tecla ORIGINAL do jogo que ela deve substituir\n(origem: " + from.Value + ")");
            if (to == null) return;
            SetMapping(from.Value, to.Value);
        }

        void AddBlock()
        {
            var from = CaptureKey("Aperte a tecla que deve ficar BLOQUEADA no jogo...");
            if (from == null) return;
            SetMapping(from.Value, Keys.None);
        }

        void EditSelected()
        {
            if (grid.CurrentRow == null || grid.CurrentRow.Index < 0 || grid.CurrentRow.Index >= mappings.Count) return;
            var m = mappings[grid.CurrentRow.Index];
            var to = CaptureKey("Nova tecla do jogo para '" + m.From + "'...");
            if (to == null) return;
            SetMapping(m.From, to.Value);
        }

        void SetMapping(Keys from, Keys to)
        {
            if (from == toggleKey) { MessageBox.Show(this, from + " é a tecla de liga/desliga. Escolha outra ou troque a tecla de liga/desliga.", Text); return; }
            for (int i = 0; i < mappings.Count; i++)
                if (mappings[i].From == from) { mappings.RemoveAt(i); break; }
            mappings.Add(new Mapping { From = from, To = to });
            Save();
        }

        void RemoveSelected()
        {
            if (grid.CurrentRow == null || grid.CurrentRow.Index < 0 || grid.CurrentRow.Index >= mappings.Count) return;
            mappings.RemoveAt(grid.CurrentRow.Index);
            Save();
        }

        void ChooseToggleKey()
        {
            var k = CaptureKey("Aperte a tecla que vai ligar/desligar o remap\n(atual: " + toggleKey + ")");
            if (k == null) return;
            toggleKey = k.Value;
            Save(); UpdateStatus();
        }

        void LaunchGame()
        {
            string dir = Path.GetDirectoryName(Application.ExecutablePath);
            string[] candidates = { Path.Combine(dir, "StageTour.exe"), Path.Combine(Path.GetDirectoryName(dir) ?? dir, "StageTour.exe") };
            foreach (var c in candidates)
            {
                if (File.Exists(c))
                {
                    try { Process.Start(new ProcessStartInfo(c) { WorkingDirectory = Path.GetDirectoryName(c), UseShellExecute = true }); }
                    catch (Exception ex) { MessageBox.Show(this, "Não consegui abrir o jogo: " + ex.Message, Text); }
                    return;
                }
            }
            MessageBox.Show(this, "StageTour.exe não encontrado. Abra o jogo normalmente (Steam ou atalho) e deixe este programa aberto.", Text);
        }

        void UpdateStatus()
        {
            chkEnabledState = chkEnabled.Checked;
            onlyGameState = chkOnlyGame.Checked;
            bool running = Process.GetProcessesByName(GameProcess).Length > 0;
            lblStatus.Text = (chkEnabled.Checked ? "Remap LIGADO" : "Remap DESLIGADO") +
                "  •  Jogo " + (running ? "aberto" : "não está aberto") +
                "  •  " + mappings.Count + " remap(s)\nAperte " + toggleKey + " a qualquer momento para ligar/desligar.";
            lblStatus.ForeColor = chkEnabled.Checked ? Color.DarkGreen : Color.DarkRed;
        }

        // ---------- config ----------
        void LoadConfig()
        {
            mappings.Clear();
            if (File.Exists(configPath))
            {
                foreach (var raw in File.ReadAllLines(configPath, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string a = line.Substring(0, eq).Trim(), b = line.Substring(eq + 1).Trim();
                    try
                    {
                        if (a.Equals("@toggle", StringComparison.OrdinalIgnoreCase)) { toggleKey = (Keys)Enum.Parse(typeof(Keys), b, true); continue; }
                        if (a.Equals("@onlygame", StringComparison.OrdinalIgnoreCase)) { chkOnlyGame.Checked = b != "0"; continue; }
                        var from = (Keys)Enum.Parse(typeof(Keys), a, true);
                        var to = (b.Length == 0 || b.Equals("None", StringComparison.OrdinalIgnoreCase)) ? Keys.None : (Keys)Enum.Parse(typeof(Keys), b, true);
                        mappings.Add(new Mapping { From = from, To = to });
                    }
                    catch { }
                }
            }
            RefreshSnapshot();
        }

        void Save()
        {
            RefreshSnapshot();
            var sb = new StringBuilder();
            sb.AppendLine("# Remaps do Stage Tour: TeclaQueVoceAperta = TeclaDoJogo   (None = bloquear)");
            sb.AppendLine("# Nomes de teclas: A-Z, D0-D9, F1-F12, Space, Enter, Escape, Up, Down, Left, Right, LShiftKey, LControlKey, NumPad0...");
            sb.AppendLine("@toggle=" + toggleKey);
            sb.AppendLine("@onlygame=" + (chkOnlyGame.Checked ? "1" : "0"));
            foreach (var m in mappings) sb.AppendLine(m.From + "=" + m.To);
            try { File.WriteAllText(configPath, sb.ToString(), Encoding.UTF8); }
            catch (Exception ex) { MessageBox.Show(this, "Não consegui salvar " + configPath + ": " + ex.Message, Text); }
            UpdateStatus();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            ReleaseAll();
            if (padPanel != null) padPanel.Stop();
            if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
            base.OnFormClosed(e);
        }

        [STAThread]
        static void Main()
        {
            bool created;
            using (var mutex = new System.Threading.Mutex(true, "StageTourRemap_SingleInstance", out created))
            {
                if (!created) { MessageBox.Show("O remapeador já está aberto.", "Stage Tour - Remapeador"); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
        }
    }
}
