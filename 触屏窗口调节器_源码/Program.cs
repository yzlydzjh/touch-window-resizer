using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("触屏窗口调节器")]
[assembly: AssemblyDescription("触摸屏窗口边缘调节工具（通用窗口版）")]
[assembly: AssemblyProduct("触屏窗口调节器")]
[assembly: AssemblyVersion("1.2.1.0")]
[assembly: AssemblyFileVersion("1.2.1.0")]
[assembly: AssemblyInformationalVersion("1.2.1 通用窗口版")]

internal static class Config
{
	internal const int GripSize = 50;
	internal const int GripInset = 5;
	internal const int MinWidth = 280;
	internal const int MinHeight = 180;
}

internal static class Program
{
	[STAThread]
	private static void Main()
	{
		bool createdNew;
		using (new Mutex(true, "TouchWindowResizer.SingleInstance.8D50C167", out createdNew))
		{
			if (!createdNew)
			{
				MessageBox.Show("程序已在运行，请查看系统托盘。", "触屏窗口调节器");
				return;
			}
			Win.SetProcessDPIAware();
			Application.EnableVisualStyles();
			Application.SetCompatibleTextRenderingDefault(defaultValue: false);
			Application.Run(new TrayApp());
		}
	}
}

internal sealed class TrayApp : ApplicationContext
{
	private static readonly uint currentPid = (uint)Process.GetCurrentProcess().Id;

	private static readonly string[] ShellProcessNames = new string[]
	{
		"textinputhost",
		"startmenuexperiencehost",
		"searchhost",
		"searchapp",
		"shellexperiencehost",
		"lockapp"
	};

	private static readonly HashSet<string> ShellClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"Progman",
		"WorkerW",
		"Shell_TrayWnd",
		"Shell_SecondaryTrayWnd",
		"TaskListThumbnailWnd",
		"ForegroundStaging",
		"ApplicationManager_ImmersiveShellWindow",
		"MultitaskingViewFrame",
		"Start",
		"Shell_InputSwitchTopLevelWindow",
		"DV2ControlHost",
		"EdgeUiInputTopWndClass",
		"XamlExplorerHostIslandWindow_WASDK",
		"Windows.UI.Core.CoreWindow",
		"Windows.Internal.Shell.TabProxyWindow",
		"#32768",
		"tooltips_class32",
		"SysShadow",
		"TaskSwitcherWnd"
	};

	private readonly NotifyIcon tray = new NotifyIcon();

	private ContextMenuStrip menu;

	private Icon appIcon;

	private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();

	private readonly System.Windows.Forms.Timer pickTimer = new System.Windows.Forms.Timer();

	private readonly Dictionary<IntPtr, Attachment> items = new Dictionary<IntPtr, Attachment>();

	private bool allMode = true;

	private bool enabled = true;

	private bool picking;

	private int ticks;

	private IntPtr lastForeground = IntPtr.Zero;

	public TrayApp()
	{
		menu = new ContextMenuStrip();
		ToolStripMenuItem status = new ToolStripMenuItem("正在扫描可调节窗口…")
		{
			Name = "status",
			Enabled = false
		};
		menu.Items.Add(status);
		menu.Items.Add(new ToolStripSeparator());
		menu.Items.Add("一键附着全部窗口", null, delegate
		{
			AttachAll(notify: true);
		});
		menu.Items.Add("仅附着当前窗口", null, delegate
		{
			AttachOne();
		});
		menu.Items.Add("选择当前窗口（3 秒后）", null, delegate
		{
			BeginPick();
		});
		ToolStripMenuItem toggle = new ToolStripMenuItem("隐藏四边按钮")
		{
			Name = "toggle"
		};
		toggle.Click += delegate
		{
			Toggle(toggle);
		};
		menu.Items.Add(toggle);
		menu.Items.Add(new ToolStripSeparator());
		menu.Items.Add("使用说明", null, delegate
		{
			Help();
		});
		menu.Items.Add("退出", null, delegate
		{
			Quit();
		});

		// 菜单一打开就把焦点交给菜单本身，避免 Win11 托盘溢出面板收起时
		// 焦点先落到程序自己的隐藏窗口/边缘按钮上，导致菜单被误判为“失去焦点”而闪退。
		menu.Opened += delegate
		{
			menu.BeginInvoke((MethodInvoker)delegate
			{
				FocusMenu();
			});
		};
		menu.Closing += delegate(object sender, ToolStripDropDownClosingEventArgs e)
		{
			if (e.CloseReason != ToolStripDropDownCloseReason.AppFocusChange)
			{
				return;
			}
			// 只有焦点仍在本程序自己的窗口（隐藏消息窗口、边缘按钮、溢出面板）时才拦下关闭；
			// 用户点到别的程序、任务栏或桌面时焦点在别的进程，菜单会照常关闭。
			IntPtr fg = Win.GetForegroundWindow();
			if (fg == IntPtr.Zero || !IsOwnWindow(fg) || fg == menu.Handle)
			{
				return;
			}
			e.Cancel = true;
			menu.BeginInvoke((MethodInvoker)delegate
			{
				FocusMenu();
			});
		};

		appIcon = LoadAppIcon();
		tray.Icon = appIcon;
		tray.Text = "触屏窗口调节器（通用窗口版）";
		tray.ContextMenuStrip = menu;
		tray.Visible = true;
		// 左键单击也打开菜单（原版只有右键能开，Win11 下很容易以为图标没反应）。
		tray.MouseClick += delegate(object sender, MouseEventArgs e)
		{
			if (e.Button == MouseButtons.Left && !menu.Visible)
			{
				ShowTrayMenu();
			}
		};

		timer.Interval = 100;
		timer.Tick += delegate
		{
			Tick();
		};
		timer.Start();

		pickTimer.Interval = 3000;
		pickTimer.Tick += delegate
		{
			FinishPick();
		};

		AttachAll(notify: false);
		Balloon("已启动", "拖动任意窗口四边的蓝色按钮即可调整大小；切换窗口时按钮会自动跟随。", ToolTipIcon.Info);
	}

	private void Tick()
	{
		IntPtr fg = GetForegroundTopWindow();
		bool ownForeground = fg != IntPtr.Zero && IsOwnWindow(fg);
		bool fgIsTarget = fg != IntPtr.Zero && !ownForeground && IsTargetWindow(fg);
		if (fgIsTarget)
		{
			lastForeground = fg;
		}

		// 托盘菜单/提示框打开时，前台窗口会变成程序自己的隐藏窗口；
		// 此时沿用上一次的前台目标窗口，保证菜单操作后按钮仍能显示在正确的窗口上。
		IntPtr active = fgIsTarget ? fg : (ownForeground ? lastForeground : IntPtr.Zero);

		// 菜单打开期间，如果焦点被程序自己的隐藏窗口或边缘按钮抢走，
		// 立刻交还给菜单：这样菜单能保持在前台，点菜单以外的地方才会正常关闭。
		if (menu != null && menu.Visible)
		{
			IntPtr menuFg = Win.GetForegroundWindow();
			if (menuFg != menu.Handle && (menuFg == IntPtr.Zero || IsOwnWindow(menuFg)))
			{
				FocusMenu();
			}
		}

		if (allMode)
		{
			if (++ticks >= 10)
			{
				ticks = 0;
				SyncWindows();
			}
			if (fgIsTarget && !items.ContainsKey(fg))
			{
				Add(fg);
				Status();
			}
		}

		List<IntPtr> dead = null;
		foreach (KeyValuePair<IntPtr, Attachment> pair in items)
		{
			if (!Usable(pair.Key))
			{
				if (dead == null)
				{
					dead = new List<IntPtr>();
				}
				dead.Add(pair.Key);
				continue;
			}
			bool show = enabled && !picking && (pair.Value.Dragging || (active != IntPtr.Zero && SameTopLevelWindow(active, pair.Key)));
			pair.Value.Refresh(show);
		}
		if (dead != null)
		{
			foreach (IntPtr h in dead)
			{
				Remove(h);
			}
			Status();
		}
	}

	private static IntPtr GetForegroundTopWindow()
	{
		IntPtr foregroundWindow = Win.GetForegroundWindow();
		if (foregroundWindow == IntPtr.Zero)
		{
			return foregroundWindow;
		}
		IntPtr ancestor = Win.GetAncestor(foregroundWindow, 2u);
		if (ancestor != IntPtr.Zero)
		{
			return ancestor;
		}
		return foregroundWindow;
	}

	private static bool SameTopLevelWindow(IntPtr a, IntPtr b)
	{
		if (a == IntPtr.Zero || b == IntPtr.Zero)
		{
			return false;
		}
		IntPtr rootA = Win.GetAncestor(a, 2u);
		if (rootA == IntPtr.Zero)
		{
			rootA = a;
		}
		IntPtr rootB = Win.GetAncestor(b, 2u);
		if (rootB == IntPtr.Zero)
		{
			rootB = b;
		}
		return rootA == rootB;
	}

	private static bool IsOwnWindow(IntPtr h)
	{
		uint pid;
		Win.GetWindowThreadProcessId(h, out pid);
		return pid == currentPid;
	}

	private void AttachAll(bool notify)
	{
		allMode = true;
		Clear();
		SyncWindows();
		if (notify)
		{
			if (items.Count > 0)
			{
				Balloon("已附着全部窗口", "已附着 " + items.Count + " 个窗口，仅前台窗口显示按钮。", ToolTipIcon.Info);
			}
			else
			{
				Balloon("等待窗口", "打开可调整大小的窗口后会自动附着。", ToolTipIcon.Info);
			}
		}
	}

	private void SyncWindows()
	{
		HashSet<IntPtr> found = new HashSet<IntPtr>();
		Win.EnumWindows(delegate(IntPtr h, IntPtr p)
		{
			if (IsTargetWindow(h))
			{
				found.Add(h);
			}
			return true;
		}, IntPtr.Zero);

		foreach (IntPtr h in found)
		{
			if (!items.ContainsKey(h))
			{
				items.Add(h, new Attachment(h));
			}
		}

		List<IntPtr> stale = null;
		foreach (IntPtr key in items.Keys)
		{
			if (!found.Contains(key))
			{
				if (stale == null)
				{
					stale = new List<IntPtr>();
				}
				stale.Add(key);
			}
		}
		if (stale != null)
		{
			foreach (IntPtr h in stale)
			{
				Remove(h);
			}
		}
		Status();
	}

	private void AttachOne()
	{
		allMode = false;
		Clear();
		IntPtr target = lastForeground;
		if (!IsTargetWindow(target))
		{
			target = GetForegroundTopWindow();
			if (!IsTargetWindow(target))
			{
				target = IntPtr.Zero;
				Win.EnumWindows(delegate(IntPtr h, IntPtr p)
				{
					if (IsTargetWindow(h))
					{
						target = h;
						return false;
					}
					return true;
				}, IntPtr.Zero);
			}
		}
		if (target != IntPtr.Zero)
		{
			Add(target);
		}
		Status();
		if (items.Count == 0)
		{
			Balloon("未找到可调节窗口", "请先打开一个可调整大小的窗口，再使用托盘菜单重试。", ToolTipIcon.Info);
		}
	}

	private void BeginPick()
	{
		picking = true;
		foreach (Attachment value in items.Values)
		{
			value.Refresh(show: false);
		}
		Balloon("请选择窗口", "请在 3 秒内点击需要调节的窗口。", ToolTipIcon.Info);
		pickTimer.Stop();
		pickTimer.Start();
	}

	private void FinishPick()
	{
		pickTimer.Stop();
		picking = false;
		IntPtr foregroundTopWindow = GetForegroundTopWindow();
		if (!IsTargetWindow(foregroundTopWindow))
		{
			Balloon("选择失败", "没有选中可调节窗口，请重试。", ToolTipIcon.Warning);
			return;
		}
		allMode = false;
		Clear();
		Add(foregroundTopWindow);
		Status();
	}

	private void Add(IntPtr h)
	{
		if (IsTargetWindow(h) && !items.ContainsKey(h))
		{
			items.Add(h, new Attachment(h));
		}
	}

	private void Remove(IntPtr h)
	{
		Attachment value;
		if (items.TryGetValue(h, out value))
		{
			value.Dispose();
			items.Remove(h);
		}
	}

	private void Clear()
	{
		foreach (Attachment value in items.Values)
		{
			value.Dispose();
		}
		items.Clear();
	}

	private void Toggle(ToolStripMenuItem toggle)
	{
		enabled = !enabled;
		toggle.Text = enabled ? "隐藏四边按钮" : "显示四边按钮";
		if (enabled)
		{
			return;
		}
		foreach (Attachment value in items.Values)
		{
			value.Refresh(show: false);
		}
	}

	private void FocusMenu()
	{
		if (menu == null || !menu.Visible)
		{
			return;
		}
		try
		{
			Win.SetForegroundWindow(menu.Handle);
		}
		catch
		{
			// 前台锁定时可能失败，下一次 Tick 会再试。
		}
	}

	private void ShowTrayMenu()
	{
		Point p = Cursor.Position;
		Size size = menu.GetPreferredSize(Size.Empty);
		Rectangle area = Screen.FromPoint(p).WorkingArea;
		// 像系统右键菜单一样，出现在光标的左上方，并留出 7px 内边距，
		// 这样快速双击托盘图标时第二下落在菜单边缘空白处，不会误触菜单项。
		int x = p.X - size.Width;
		int y = p.Y - size.Height + 7;
		if (x < area.Left)
		{
			x = area.Left;
		}
		if (x + size.Width > area.Right)
		{
			x = area.Right - size.Width;
		}
		if (y < area.Top)
		{
			y = area.Top;
		}
		if (y + size.Height > area.Bottom)
		{
			y = area.Bottom - size.Height;
		}
		menu.Show(new Point(x, y));
		FocusMenu();
	}

	private void Status()
	{
		if (tray.ContextMenuStrip == null)
		{
			return;
		}
		ToolStripItem status = tray.ContextMenuStrip.Items["status"];
		if (status == null)
		{
			return;
		}
		if (allMode)
		{
			status.Text = items.Count > 0 ? ("全部窗口模式：已附着 " + items.Count + " 个窗口") : "全部窗口模式：等待窗口";
		}
		else
		{
			status.Text = items.Count > 0 ? ("单窗口模式：已附着 " + items.Count + " 个窗口") : "未附着窗口";
		}
	}

	private static bool Usable(IntPtr h)
	{
		if (h == IntPtr.Zero || !Win.IsWindow(h) || !Win.IsWindowVisible(h))
		{
			return false;
		}
		uint pid;
		Win.GetWindowThreadProcessId(h, out pid);
		if (pid == 0 || pid == currentPid)
		{
			return false;
		}
		StringBuilder title = new StringBuilder(256);
		Win.GetWindowText(h, title, title.Capacity);
		for (int i = 0; i < title.Length; i++)
		{
			if (!char.IsWhiteSpace(title[i]))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// 判断一个顶层窗口是否属于“可调节的主要窗口”。
	/// 排除桌面/任务栏/开始菜单等系统外壳、弹出菜单、工具面板、模态对话框、最小化及被 DWM 隐藏的窗口。
	/// </summary>
	private static bool IsTargetWindow(IntPtr h)
	{
		if (!Usable(h) || Win.IsIconic(h))
		{
			return false;
		}
		int style = Win.GetWindowLong(h, Win.GWL_STYLE);
		int exStyle = Win.GetWindowLong(h, Win.GWL_EXSTYLE);
		if ((style & Win.WS_THICKFRAME) == 0 && (style & Win.WS_MAXIMIZEBOX) == 0)
		{
			return false;
		}
		if ((exStyle & Win.WS_EX_TOOLWINDOW) != 0 || (exStyle & Win.WS_EX_NOACTIVATE) != 0 || (exStyle & Win.WS_EX_TRANSPARENT) != 0)
		{
			return false;
		}
		if (Win.GetWindow(h, Win.GW_OWNER) != IntPtr.Zero)
		{
			return false;
		}
		Win.RECT rect;
		if (!Win.GetWindowRect(h, out rect) || rect.Width < Config.MinWidth || rect.Height < Config.MinHeight)
		{
			return false;
		}
		string className = Win.ClassName(h);
		if (className.Length > 0 && ShellClasses.Contains(className))
		{
			return false;
		}
		if (Win.IsCloaked(h))
		{
			return false;
		}
		if (IsShellProcess(h))
		{
			return false;
		}
		return true;
	}

	private static bool IsShellProcess(IntPtr h)
	{
		try
		{
			uint pid;
			Win.GetWindowThreadProcessId(h, out pid);
			if (pid == 0)
			{
				return true;
			}
			string name = Process.GetProcessById((int)pid).ProcessName.ToLowerInvariant();
			for (int i = 0; i < ShellProcessNames.Length; i++)
			{
				if (name == ShellProcessNames[i])
				{
					return true;
				}
			}
		}
		catch
		{
			// 进程已退出或无权读取时，交给窗口样式/类名规则判断。
		}
		return false;
	}

	private void Help()
	{
		MessageBox.Show(
			"拖动任意窗口四边的蓝色按钮即可调整窗口大小。\n\n" +
			"窗口位于前台时按钮显示；切换到其他窗口时按钮会自动隐藏。\n\n" +
			"默认自动附着所有可调整大小的主要窗口（浏览器、资源管理器、Office/WPS、微信、QQ、钉钉、设置等）。\n" +
			"桌面、任务栏、开始菜单、右键菜单、浮动工具面板、固定大小的对话框以及最小化的窗口会被自动忽略。\n\n" +
			"如果目标窗口以管理员身份运行，请右键以管理员身份运行本工具，否则系统会阻止调整。\n\n" +
			"托盘菜单（左键或右键点击托盘图标）：一键附着全部窗口、仅附着当前窗口、3 秒内选择任意窗口、隐藏/显示四边按钮、使用说明、退出。",
			"触屏窗口调节器");
	}

	private static Icon LoadAppIcon()
	{
		try
		{
			using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("TouchWindowResizer.app.ico"))
			{
				if (stream != null)
				{
					return new Icon(stream, SystemInformation.SmallIconSize);
				}
			}
		}
		catch
		{
			// 资源缺失时退回 exe 内嵌图标。
		}
		try
		{
			return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
		}
		catch
		{
			return SystemIcons.Application;
		}
	}

	private void Balloon(string title, string text, ToolTipIcon icon)
	{
		tray.BalloonTipTitle = title;
		tray.BalloonTipText = text;
		tray.BalloonTipIcon = icon;
		tray.ShowBalloonTip(3000);
	}

	private void Quit()
	{
		timer.Stop();
		pickTimer.Stop();
		Clear();
		tray.Visible = false;
		tray.Dispose();
		if (appIcon != null && appIcon != SystemIcons.Application)
		{
			appIcon.Dispose();
		}
		ExitThread();
	}
}

internal sealed class Attachment : IDisposable
{
	public readonly IntPtr Hwnd;

	private readonly Grip[] grips;

	public bool Dragging
	{
		get
		{
			for (int i = 0; i < grips.Length; i++)
			{
				if (grips[i].Dragging)
				{
					return true;
				}
			}
			return false;
		}
	}

	public Attachment(IntPtr h)
	{
		Hwnd = h;
		grips = new Grip[4]
		{
			new Grip(Edge.Left, this),
			new Grip(Edge.Top, this),
			new Grip(Edge.Right, this),
			new Grip(Edge.Bottom, this)
		};
	}

	public void Refresh(bool show)
	{
		if (!show || Win.IsIconic(Hwnd))
		{
			Hide();
			return;
		}
		Win.RECT r;
		if (!Win.GetWindowRect(Hwnd, out r) || r.Width < 120 || r.Height < 100)
		{
			Hide();
			return;
		}
		int size = Config.GripSize;
		int inset = Config.GripInset;
		// 窗口超出屏幕（贴边/全屏/标题栏在屏幕外）时，仍把按钮限制在屏幕内，保证可点。
		Rectangle screen = SystemInformation.VirtualScreen;
		int minX = screen.Left + 4;
		int maxX = screen.Right - size - 4;
		int minY = screen.Top + 4;
		int maxY = screen.Bottom - size - 4;
		Place(grips[0], Clamp(r.Left + inset, minX, maxX), Clamp(r.Top + (r.Height - size) / 2, minY, maxY), size);
		Place(grips[1], Clamp(r.Left + (r.Width - size) / 2, minX, maxX), Clamp(r.Top + inset, minY, maxY), size);
		Place(grips[2], Clamp(r.Right - size - inset, minX, maxX), Clamp(r.Top + (r.Height - size) / 2, minY, maxY), size);
		Place(grips[3], Clamp(r.Left + (r.Width - size) / 2, minX, maxX), Clamp(r.Bottom - size - inset, minY, maxY), size);
	}

	private static int Clamp(int value, int min, int max)
	{
		if (max < min)
		{
			return min;
		}
		if (value < min)
		{
			return min;
		}
		if (value > max)
		{
			return max;
		}
		return value;
	}

	private static void Place(Grip g, int x, int y, int s)
	{
		if (g.Bounds != new Rectangle(x, y, s, s))
		{
			g.SetBounds(x, y, s, s);
		}
		if (!g.Visible)
		{
			g.Show();
		}
	}

	private void Hide()
	{
		for (int i = 0; i < grips.Length; i++)
		{
			if (grips[i].Visible)
			{
				grips[i].Hide();
			}
		}
	}

	public void Dispose()
	{
		for (int i = 0; i < grips.Length; i++)
		{
			grips[i].Dispose();
		}
	}
}

internal enum Edge
{
	Left,
	Top,
	Right,
	Bottom
}

internal sealed class Grip : Form
{
	private readonly Edge edge;

	private readonly Attachment owner;

	private Point start;

	private Win.RECT rect;

	public bool Dragging { get; private set; }

	protected override bool ShowWithoutActivation
	{
		get
		{
			return true;
		}
	}

	protected override CreateParams CreateParams
	{
		get
		{
			CreateParams createParams = base.CreateParams;
			createParams.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
			return createParams;
		}
	}

	public Grip(Edge edge, Attachment owner)
	{
		this.edge = edge;
		this.owner = owner;
		base.FormBorderStyle = FormBorderStyle.None;
		base.ShowInTaskbar = false;
		base.TopMost = true;
		BackColor = Color.FromArgb(24, 119, 242);
		base.Opacity = 0.88;
		DoubleBuffered = true;
		Cursor = (edge == Edge.Left || edge == Edge.Right) ? Cursors.SizeWE : Cursors.SizeNS;
		base.MouseDown += Down;
		base.MouseMove += MoveGrip;
		base.MouseUp += Up;
	}

	protected override void OnResize(EventArgs e)
	{
		base.OnResize(e);
		using (GraphicsPath graphicsPath = new GraphicsPath())
		{
			graphicsPath.AddEllipse(base.ClientRectangle);
			Region old = base.Region;
			base.Region = new Region(graphicsPath);
			if (old != null)
			{
				old.Dispose();
			}
		}
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		base.OnPaint(e);
		e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
		using (Pen pen = new Pen(Color.White, 4f))
		{
			pen.EndCap = LineCap.Round;
			pen.StartCap = LineCap.Round;
			int mid = base.Width / 2;
			if (edge == Edge.Left || edge == Edge.Right)
			{
				e.Graphics.DrawLine(pen, 15, mid, base.Width - 15, mid);
				e.Graphics.DrawLine(pen, 15, mid, 22, mid - 7);
				e.Graphics.DrawLine(pen, 15, mid, 22, mid + 7);
				e.Graphics.DrawLine(pen, base.Width - 15, mid, base.Width - 22, mid - 7);
				e.Graphics.DrawLine(pen, base.Width - 15, mid, base.Width - 22, mid + 7);
			}
			else
			{
				e.Graphics.DrawLine(pen, mid, 15, mid, base.Height - 15);
				e.Graphics.DrawLine(pen, mid, 15, mid - 7, 22);
				e.Graphics.DrawLine(pen, mid, 15, mid + 7, 22);
				e.Graphics.DrawLine(pen, mid, base.Height - 15, mid - 7, base.Height - 22);
				e.Graphics.DrawLine(pen, mid, base.Height - 15, mid + 7, base.Height - 22);
			}
		}
	}

	private void Down(object s, MouseEventArgs e)
	{
		if (e.Button != MouseButtons.Left)
		{
			return;
		}
		if (Win.IsZoomed(owner.Hwnd))
		{
			Win.ShowWindow(owner.Hwnd, 9);
			Thread.Sleep(80);
		}
		if (Win.GetWindowRect(owner.Hwnd, out rect))
		{
			start = Cursor.Position;
			Dragging = true;
			base.Capture = true;
		}
	}

	private void MoveGrip(object s, MouseEventArgs e)
	{
		if (!Dragging || !Win.IsWindow(owner.Hwnd))
		{
			return;
		}
		Point position = Cursor.Position;
		int dx = position.X - start.X;
		int dy = position.Y - start.Y;
		int left = rect.Left;
		int top = rect.Top;
		int right = rect.Right;
		int bottom = rect.Bottom;
		switch (edge)
		{
		case Edge.Left:
			left = Math.Min(left + dx, right - Config.MinWidth);
			break;
		case Edge.Top:
			top = Math.Min(top + dy, bottom - Config.MinHeight);
			break;
		case Edge.Right:
			right = Math.Max(right + dx, left + Config.MinWidth);
			break;
		case Edge.Bottom:
			bottom = Math.Max(bottom + dy, top + Config.MinHeight);
			break;
		}
		Win.SetWindowPos(owner.Hwnd, IntPtr.Zero, left, top, right - left, bottom - top, 532u);
		owner.Refresh(show: true);
	}

	private void Up(object s, MouseEventArgs e)
	{
		Dragging = false;
		base.Capture = false;
		owner.Refresh(show: true);
	}
}

internal static class Win
{
	internal delegate bool EnumProc(IntPtr h, IntPtr p);

	internal const int GWL_STYLE = -16;
	internal const int GWL_EXSTYLE = -20;
	internal const uint GW_OWNER = 4u;
	internal const int WS_THICKFRAME = 0x00040000;
	internal const int WS_MAXIMIZEBOX = 0x00010000;
	internal const int WS_EX_TOOLWINDOW = 0x00000080;
	internal const int WS_EX_NOACTIVATE = 0x08000000;
	internal const int WS_EX_TRANSPARENT = 0x00000020;

	internal struct RECT
	{
		public int Left;
		public int Top;
		public int Right;
		public int Bottom;

		public int Width
		{
			get
			{
				return Right - Left;
			}
		}

		public int Height
		{
			get
			{
				return Bottom - Top;
			}
		}
	}

	[DllImport("user32.dll")]
	internal static extern bool SetProcessDPIAware();

	[DllImport("user32.dll")]
	internal static extern IntPtr GetForegroundWindow();

	[DllImport("user32.dll")]
	internal static extern bool SetForegroundWindow(IntPtr h);

	[DllImport("user32.dll")]
	internal static extern IntPtr GetAncestor(IntPtr h, uint flags);

	[DllImport("user32.dll")]
	internal static extern bool EnumWindows(EnumProc cb, IntPtr p);

	[DllImport("user32.dll")]
	internal static extern bool IsWindow(IntPtr h);

	[DllImport("user32.dll")]
	internal static extern bool IsWindowVisible(IntPtr h);

	[DllImport("user32.dll")]
	internal static extern bool IsIconic(IntPtr h);

	[DllImport("user32.dll")]
	internal static extern bool IsZoomed(IntPtr h);

	[DllImport("user32.dll")]
	internal static extern bool ShowWindow(IntPtr h, int c);

	[DllImport("user32.dll")]
	internal static extern bool GetWindowRect(IntPtr h, out RECT r);

	[DllImport("user32.dll")]
	internal static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	internal static extern int GetWindowText(IntPtr h, StringBuilder s, int n);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
	internal static extern int GetClassName(IntPtr h, StringBuilder s, int n);

	[DllImport("user32.dll")]
	internal static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int z, uint flags);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowLongW")]
	internal static extern int GetWindowLong(IntPtr h, int index);

	[DllImport("user32.dll")]
	internal static extern IntPtr GetWindow(IntPtr h, uint cmd);

	[DllImport("dwmapi.dll")]
	internal static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

	internal static string ClassName(IntPtr h)
	{
		StringBuilder sb = new StringBuilder(256);
		GetClassName(h, sb, sb.Capacity);
		return sb.ToString();
	}

	internal static bool IsCloaked(IntPtr h)
	{
		try
		{
			int cloaked;
			if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0)
			{
				return cloaked != 0;
			}
		}
		catch
		{
			// 旧系统或 dwmapi 不可用时按未隐藏处理。
		}
		return false;
	}
}
