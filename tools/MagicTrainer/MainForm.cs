using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace MagicTrainer;

internal sealed class MainForm : Form
{
	const int HOTKEY_ID = 0x4D54;
	const int WM_HOTKEY = 0x0312;
	const uint VK_F8 = 0x77;
	[StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
	[StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
	[DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
	[DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hWnd, ref POINT p);
	[DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
	[DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
	[DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
	[DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

	TrainerClient mClient;
	JsonObject mCatalog;
	JsonObject mSnapshot;
	readonly Dictionary<string, DataGridView> mGrids = new Dictionary<string, DataGridView>();
	readonly Dictionary<string, DataTable> mTables = new Dictionary<string, DataTable>();
	string mSelectedHandle = string.Empty;
	string mSelectedKind = string.Empty;
	bool mUpdating, mBusy;

	Label mLblConn, mLblPreview, mLblSelected;
	ToolStripStatusLabel mLblCounts;
	TextBox mTxtSpellFilter;
	CheckBox mChkAuto, mChkPreventPause;
	DataGridView mInspector;
	ComboBox mCmbKind, mCmbType, mCmbSpell;
	NumericUpDown mNumRow, mNumCol, mNumX, mNumY, mNumVx, mNumVy, mNumVz, mNumInterval, mNumSun, mNumCoins, mNumSpeed;
	System.Windows.Forms.Timer mPollTimer, mCursorTimer;
	string mHoverHandle = string.Empty;
	bool mHotkeyOk;

	static readonly (string key, string header, int width)[] ColPlants =
	{
		("handle","句柄",130),("typeName","植物类型",250),("typeId","类型ID",65),("row","行",48),("col","列",48),("x","X",65),("y","Y",65),("health","当前血量",85),("maxHealth","最大血量",85),("alive","存活",55),("charmed","被魅惑",70),("asleep","睡眠",55),("statuses","状态",180),("bindings","法术绑定",240)
	};
	static readonly (string key, string header, int width)[] ColZombies =
	{
		("handle","句柄",130),("typeName","僵尸类型/原型",280),("typeId","类型ID",65),("row","行",48),("x","X",70),("y","Y",70),("health","本体血量",85),("maxHealth","最大血量",85),("velocityX","速度",75),("helmType","原版护甲",110),("helmHealth","护甲HP",75),("helmMaxHealth","护甲上限",80),("armorHeadName","MOD防具",140),("armorHeadHealth","MOD护甲HP",90),("chilled","冰冻减速",75),("buttered","黄油",65),("frozen","冰冻",55),("eating","啃食",55),("mindControlled","原版魅惑",80),("statuses","MOD状态",170),("bindings","法术绑定",240),("heldSpells","持有法术",200)
	};
	static readonly (string key, string header, int width)[] ColProjectiles =
	{
		("handle","句柄",130),("typeName","子弹类型",270),("typeId","类型ID",65),("row","行",48),("x","X",75),("y","Y",75),("velocityX","VX",75),("velocityY","VY",75),("velocityZ","VZ",75),("motion","运动",115),("age","年龄",60),("damageFlags","伤害标志",85),("fromCharmed","倒戈植物弹",90),("dead","死亡",55)
	};
	static readonly (string key, string header, int width)[] ColCoins =
	{
		("handle","句柄",130),("typeName","金币/阳光类型",210),("typeId","类型ID",65),("category","来源",60),("x","X",80),("y","Y",80),("velocityX","VX",80),("velocityY","VY",80),("value","面值",65),("age","年龄",65),("collecting","收集动画",80)
	};
	static readonly (string key, string header, int width)[] ColGrids =
	{
		("handle","句柄",130),("typeName","格子物品类型",250),("typeId","类型ID",65),("category","来源",60),("row","行",48),("col","列",48),("x","X",75),("y","Y",75),("width","宽",55),("height","高",55),("counter","计数/耐久",95),("timer2","受击计时",80),("state","状态",65),("transparent","透明度计数",85),("age","年龄",65)
	};
	static readonly (string key, string header, int width)[] ColBindings =
	{
		("id","绑定ID",80),("spellId","法术ID",270),("name","法术名称",180),("triggers","触发方式",170),("interval","间隔tick",85),("owner","归属",130)
	};

	public MainForm()
	{
		Text = "魔法版外置调试器 · MagicTrainer";
		Width = 1560; Height = 940; MinimumSize = new Size(1100, 700);
		StartPosition = FormStartPosition.CenterScreen;
		Font = new Font("Microsoft YaHei UI", 9F);
		BuildUi();
		mPollTimer = new System.Windows.Forms.Timer { Interval = 450 };
		mPollTimer.Tick += async (s, e) => { if (mChkAuto.Checked && !mBusy) await RefreshSnapshotAsync(false); };
		mCursorTimer = new System.Windows.Forms.Timer { Interval = 120 };
		mCursorTimer.Tick += async (s, e) => await HoverPreviewAsync();
		mPollTimer.Start(); mCursorTimer.Start();
		Load += async (s, e) => await ConnectGameAsync();
	}

	protected override void OnHandleCreated(EventArgs e)
	{
		base.OnHandleCreated(e);
		mHotkeyOk = RegisterHotKey(Handle, HOTKEY_ID, 0, VK_F8);
	}
	protected override void OnHandleDestroyed(EventArgs e)
	{
		try { if (mHotkeyOk) UnregisterHotKey(Handle, HOTKEY_ID); } catch { }
		base.OnHandleDestroyed(e);
	}
	protected override void OnFormClosing(FormClosingEventArgs e)
	{
		mPollTimer?.Stop(); mCursorTimer?.Stop(); mClient?.Dispose(); mClient = null;
		base.OnFormClosing(e);
	}
	protected override void WndProc(ref Message m)
	{
		if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID) { _ = CaptureGameMouseAsync(true); return; }
		base.WndProc(ref m);
	}

	void BuildUi()
	{
		Panel top = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(8, 6, 8, 4), BackColor = Color.FromArgb(244, 246, 250) };
		Button btnConnect = new Button { Text = "连接 / 重连游戏", Left = 8, Top = 7, Width = 140, Height = 29 };
		btnConnect.Click += async (s, e) => await ConnectGameAsync();
		Button btnRefresh = new Button { Text = "立即刷新监视", Left = 155, Top = 7, Width = 125, Height = 29 };
		btnRefresh.Click += async (s, e) => await RefreshSnapshotAsync(true);
		mChkAuto = new CheckBox { Text = "自动刷新(450ms)", Left = 292, Top = 11, Width = 140, Checked = true, AutoSize = true };
		mLblConn = new Label { Left = 448, Top = 12, AutoSize = true, Text = "未连接" };
		mLblPreview = new Label { Left = 820, Top = 12, AutoSize = true, ForeColor = Color.FromArgb(20, 90, 160), Text = "鼠标拾取预览：先将游戏置于前台" };
		mLblPreview.Anchor = AnchorStyles.Top | AnchorStyles.Right;
		top.Controls.AddRange(new Control[] { btnConnect, btnRefresh, mChkAuto, mLblConn, mLblPreview });
		top.Resize += (s, e) => { mLblPreview.Left = Math.Max(520, top.Width - 520); };
		Controls.Add(top);

		TabControl mainTabs = new TabControl { Dock = DockStyle.Fill };
		mainTabs.TabPages.Add(BuildMonitorPage());
		mainTabs.TabPages.Add(BuildOperationsPage());
		Controls.Add(mainTabs);
		mainTabs.BringToFront();
		StatusStrip strip = new StatusStrip();
		mLblCounts = new ToolStripStatusLabel("等待连接。F8：捕获游戏鼠标位置到放置坐标（不切出游戏）。");
		strip.Items.Add(mLblCounts);
		Controls.Add(strip);
	}

	TabPage BuildMonitorPage()
	{
		TabPage page = new TabPage("监视（只读属性 + 可编辑常用字段）");
		SplitContainer split = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 1040, FixedPanel = FixedPanel.Panel2 };
		TabControl cats = new TabControl { Dock = DockStyle.Fill };
		AddGridTab(cats, "plants", "植物", ColPlants);
		AddGridTab(cats, "zombies", "僵尸", ColZombies);
		AddGridTab(cats, "projectiles", "子弹", ColProjectiles);
		AddGridTab(cats, "coins", "金币/阳光", ColCoins);
		AddGridTab(cats, "gridItems", "格子物品", ColGrids);
		DataGridView bgrid = AddGridTab(cats, "allBindings", "全部法术绑定", ColBindings);
		bgrid.SelectionChanged += (s, e) => { if (!mUpdating && bgrid.SelectedRows.Count > 0) { mLblSelected.Text = "全局绑定（请在实体页选择对象操作）"; mSelectedHandle = string.Empty; mSelectedKind = string.Empty; } };
		split.Panel1.Controls.Add(cats);

		Panel right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6) };
		mLblSelected = new Label { Dock = DockStyle.Top, Height = 38, Text = "未选择对象", Font = new Font(Font, FontStyle.Bold), AutoEllipsis = true };
		FlowLayoutPanel btns = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, WrapContents = false };
		Button apply = new Button { Text = "应用修改", Width = 95, Height = 28 };
		apply.Click += async (s, e) => await ApplyInspectorAsync();
		Button remove = new Button { Text = "移除对象", Width = 95, Height = 28 };
		remove.Click += async (s, e) => await RemoveSelectedAsync();
		Button bindSel = new Button { Text = "绑定下方所选法术", Width = 150, Height = 28 };
		bindSel.Click += async (s, e) => await BindSelectedAsync();
		Button unbind = new Button { Text = "解除该对象全部法术", Width = 160, Height = 28 };
		unbind.Click += async (s, e) => await UnbindSelectedAsync();
		btns.Controls.AddRange(new Control[] { apply, remove, bindSel, unbind });
		mInspector = new DataGridView { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, BackgroundColor = SystemColors.Window, SelectionMode = DataGridViewSelectionMode.CellSelect, EditMode = DataGridViewEditMode.EditOnEnter };
		mInspector.Columns.Add(new DataGridViewTextBoxColumn { Name = "prop", HeaderText = "属性", ReadOnly = true, Width = 175 });
		mInspector.Columns.Add(new DataGridViewTextBoxColumn { Name = "value", HeaderText = "值（常用字段可直接编辑后点“应用修改”）", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
		mInspector.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
		Label hint = new Label { Dock = DockStyle.Bottom, Height = 44, ForeColor = Color.DimGray, Text = "可编辑：植物 health/maxHealth/row/col/x/y/asleep/charmed/form/launchCounter；\r\n僵尸 health/maxHealth/row/x/y/velocityX/helmHealth/helmMaxHealth/chilled/buttered/frozen/mindControlled；其余按快照显示。" };
		right.Controls.Add(mInspector); right.Controls.Add(hint); right.Controls.Add(btns); right.Controls.Add(mLblSelected);
		split.Panel2.Controls.Add(right);
		page.Controls.Add(split);
		return page;
	}

	DataGridView AddGridTab(TabControl cats, string key, string title, (string key, string header, int width)[] cols)
	{
		DataTable dt = new DataTable();
		foreach (var c in cols) dt.Columns.Add(c.key, typeof(object));
		mTables[key] = dt;
		DataGridView g = new DataGridView { Dock = DockStyle.Fill, DataSource = dt, AutoGenerateColumns = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false, ReadOnly = true, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, BackgroundColor = SystemColors.Window, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None };
		foreach (var c in cols)
		{
			g.Columns.Add(new DataGridViewTextBoxColumn { Name = c.key, DataPropertyName = c.key, HeaderText = c.header, Width = c.width, SortMode = DataGridViewColumnSortMode.NotSortable });
			if (c.key == "handle") g.Columns[c.key].Visible = false;
			g.Columns[c.key].DefaultCellStyle.WrapMode = DataGridViewTriState.False;
		}
		// 全局法术绑定表没有实体 handle 列，不能复用实体选中 inspector 回调。
		if (cols.Any(c => c.key == "handle"))
			g.SelectionChanged += (s, e) => OnRowSelected(key, g);
		mGrids[key] = g;
		TabPage tp = new TabPage(title); tp.Controls.Add(g); cats.TabPages.Add(tp);
		return g;
	}

	TabPage BuildOperationsPage()
	{
		TabPage page = new TabPage("操作（放置 / 绑定 / 修改）");
		FlowLayoutPanel flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(10) };

		// ---------- 放置 ----------
		GroupBox gPlace = new GroupBox { Text = "放置实体", Width = 1160, Height = 235 };
		gPlace.Controls.Add(L("类别", 18, 32)); mCmbKind = new ComboBox { Left = 62, Top = 28, Width = 120, DropDownStyle = ComboBoxStyle.DropDownList }; gPlace.Controls.Add(mCmbKind);
		gPlace.Controls.Add(L("类型", 200, 32)); mCmbType = new ComboBox { Left = 244, Top = 28, Width = 610, DropDownStyle = ComboBoxStyle.DropDownList }; gPlace.Controls.Add(mCmbType);
		mCmbKind.Items.Add(new ComboItem("plant", "植物")); mCmbKind.Items.Add(new ComboItem("zombie", "僵尸/精英")); mCmbKind.Items.Add(new ComboItem("projectile", "子弹")); mCmbKind.Items.Add(new ComboItem("coin", "金币/阳光")); mCmbKind.Items.Add(new ComboItem("grid", "格子物品"));
		mCmbKind.SelectedIndexChanged += (s, e) => FillPlaceTypes();
		gPlace.Controls.Add(L("行", 875, 32)); mNumRow = Num(910, 28, 90, -1, 30, 0); gPlace.Controls.Add(mNumRow);
		gPlace.Controls.Add(L("列", 1010, 32)); mNumCol = Num(1045, 28, 70, -1, 30, 0); gPlace.Controls.Add(mNumCol);
		gPlace.Controls.Add(L("X(设计像素)", 18, 72)); mNumX = Num(110, 68, 130, -10000, 10000, 2); gPlace.Controls.Add(mNumX);
		gPlace.Controls.Add(L("Y(设计像素)", 260, 72)); mNumY = Num(355, 68, 130, -10000, 10000, 2); gPlace.Controls.Add(mNumY);
		gPlace.Controls.Add(L("子弹VX", 515, 72)); mNumVx = Num(580, 68, 100, -100, 100, 3); gPlace.Controls.Add(mNumVx);
		gPlace.Controls.Add(L("VY", 700, 72)); mNumVy = Num(730, 68, 100, -100, 100, 3); gPlace.Controls.Add(mNumVy);
		gPlace.Controls.Add(L("VZ", 850, 72)); mNumVz = Num(880, 68, 100, -100, 100, 3); gPlace.Controls.Add(mNumVz);
		Button bGrid = new Button { Text = "按格子/行放置", Left = 18, Top = 116, Width = 160, Height = 32 }; bGrid.Click += async (s, e) => await DoPlaceAsync(false); gPlace.Controls.Add(bGrid);
		Button bXY = new Button { Text = "按坐标 X/Y 放置", Left = 188, Top = 116, Width = 170, Height = 32 }; bXY.Click += async (s, e) => await DoPlaceAsync(true); gPlace.Controls.Add(bXY);
		Button bPick = new Button { Text = "捕获游戏鼠标位置 (F8)", Left = 368, Top = 116, Width = 210, Height = 32 }; bPick.Click += async (s, e) => await CaptureGameMouseAsync(false); gPlace.Controls.Add(bPick);
		Label placeHint = new Label { Left = 18, Top = 158, Width = 1110, Height = 62, ForeColor = Color.DimGray, Text = "格放置：植物用行+列；僵尸用行+列(X=格左)；子弹用行+列；金币/格子物品用行+列。\r\n坐标放置：植物/金币/子弹/僵尸用 X+Y（子弹需有效行）；格子物品仍按格。精确坐标采用设计像素；鼠标预览坐标为换算值。\r\n注：植物调用原版 AddPlant（不可种格会失败）；MOD 自定义植物/精英僵尸/自定义子弹/自定义格位物品由注册表解析。" };
		gPlace.Controls.Add(placeHint);
		flow.Controls.Add(gPlace);

		// ---------- 绑定 ----------
		GroupBox gBind = new GroupBox { Text = "法术绑定 / 解除（目标取“监视”页当前选中对象）", Width = 1160, Height = 142 };
		gBind.Controls.Add(L("目标", 18, 32)); Label sel = new Label { Left = 58, Top = 32, Width = 415, Height = 24, Text = "未选择（在监视页选植物/僵尸/其他对象）", BorderStyle = BorderStyle.FixedSingle, AutoEllipsis = true, BackColor = SystemColors.ControlLightLight }; gBind.Controls.Add(sel); mLblBindTarget = sel;
		gBind.Controls.Add(L("检索法术", 490, 32)); mTxtSpellFilter = new TextBox { Left = 565, Top = 28, Width = 150 }; mTxtSpellFilter.TextChanged += (s, e) => FillSpells(); gBind.Controls.Add(mTxtSpellFilter);
		gBind.Controls.Add(L("法术", 18, 76)); mCmbSpell = new ComboBox { Left = 62, Top = 72, Width = 690, DropDownStyle = ComboBoxStyle.DropDownList }; gBind.Controls.Add(mCmbSpell);
		gBind.Controls.Add(L("周期tick", 770, 76)); mNumInterval = Num(840, 72, 85, 1, 1000000, 0); mNumInterval.Value = 180; gBind.Controls.Add(mNumInterval);
		Button bind = new Button { Text = "绑定到选中对象", Left = 945, Top = 28, Width = 190, Height = 32 }; bind.Click += async (s, e) => await BindSelectedAsync(); gBind.Controls.Add(bind);
		Button unbind = new Button { Text = "解除选中对象全部绑定", Left = 945, Top = 68, Width = 190, Height = 32 }; unbind.Click += async (s, e) => await UnbindSelectedAsync(); gBind.Controls.Add(unbind);
		gBind.Controls.Add(new Label { Left = 18, Top = 108, Width = 900, AutoSize = false, Height = 22, ForeColor = Color.DimGray, Text = "僵尸：调用随机抽取附件语义（如僵尸闹市/普通僵尸精英等自动按各法术正确触发）；其他目标：SpellBindings 周期绑定。周期仅对周期型/通用绑定生效。" });
		flow.Controls.Add(gBind);

		// ---------- Board ----------
		GroupBox gBoard = new GroupBox { Text = "Board 常用操作", Width = 1160, Height = 138 };
		gBoard.Controls.Add(L("阳光", 18, 36)); mNumSun = Num(62, 32, 105, 0, 99990, 0); gBoard.Controls.Add(mNumSun);
		gBoard.Controls.Add(L("金币", 190, 36)); mNumCoins = Num(235, 32, 105, 0, 99999, 0); gBoard.Controls.Add(mNumCoins);
		gBoard.Controls.Add(L("逻辑倍速(1-20)", 365, 36)); mNumSpeed = Num(480, 32, 65, 1, 20, 0); mNumSpeed.Value = 1; gBoard.Controls.Add(mNumSpeed);
		mChkPreventPause = new CheckBox { Text = "禁止自动/手动暂停棋盘", Left = 575, Top = 35, Width = 210 }; gBoard.Controls.Add(mChkPreventPause);
		Button apply = new Button { Text = "应用 Board 设置", Left = 18, Top = 80, Width = 165, Height = 32 }; apply.Click += async (s, e) => await ApplyBoardAsync(); gBoard.Controls.Add(apply);
		Button kill = new Button { Text = "清除场上全部僵尸", Left = 198, Top = 80, Width = 180, Height = 32 }; kill.Click += async (s, e) => { if (Confirm("确认清除当前棋盘全部存活僵尸？")) await ClientOpAsync(new JsonObject { ["op"] = "board", ["action"] = "killzombies" }); }; gBoard.Controls.Add(kill);
		gBoard.Controls.Add(new Label { Left = 18, Top = 112, Width = 1090, Height = 20, ForeColor = Color.DimGray, Text = "阳光/金币为本局数值；倍速与禁止暂停属于当前游戏进程的调试状态（退出后不写入存档，除非其它 MOD 自行保存）。" });
		flow.Controls.Add(gBoard);
		page.Controls.Add(flow);
		return page;
	}
	Label mLblBindTarget;

	static Label L(string text, int x, int y) { return new Label { Text = text, Left = x, Top = y, AutoSize = true }; }
	static NumericUpDown Num(int x, int y, int w, decimal min, decimal max, int decimals)
	{
		return new NumericUpDown { Left = x, Top = y, Width = w, Minimum = min, Maximum = max, DecimalPlaces = decimals, Increment = decimals > 0 ? 1m : 1m, TextAlign = HorizontalAlignment.Right };
	}
	bool Confirm(string msg) { return MessageBox.Show(this, msg, "MagicTrainer", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK; }

	sealed class ComboItem
	{
		public readonly string Key, Label;
		public ComboItem(string key, string label) { Key = key; Label = label; }
		public override string ToString() { return Label; }
	}

	async Task ConnectGameAsync()
	{
		try { mClient?.Dispose(); } catch { }
		mClient = null; mCatalog = null; mSnapshot = null;
		string err = string.Empty;
		TrainerClient connected = null;
		mLblConn.Text = "正在寻找已加载调试桥的游戏进程…"; mLblConn.ForeColor = SystemColors.ControlText;
		await Task.Run(() => { connected = TrainerClient.Connect(out err); });
		mClient = connected;
		if (mClient == null) { mLblConn.Text = "未连接"; mLblCounts.Text = err; return; }
		try
		{
			JsonObject cat = await mClient.RequestAsync(new JsonObject { ["op"] = "catalog" });
			if (cat == null || !(cat["ok"]?.GetValue<bool>() ?? false)) throw new Exception("目录请求失败");
			mCatalog = cat;
			mLblConn.Text = "已连接 LAWN PID=" + mClient.Pid + " · 原版+MOD 目录已加载";
			mLblConn.ForeColor = Color.ForestGreen;
			if (mCmbKind.SelectedIndex < 0) mCmbKind.SelectedIndex = 0; else FillPlaceTypes();
			FillSpells();
			await RefreshSnapshotAsync(true);
		}
		catch (Exception ex) { mLblCounts.Text = "连接后初始化失败：" + ex.Message; }
	}

	void FillPlaceTypes()
	{
		mCmbType.Items.Clear();
		if (mCatalog == null || mCmbKind.SelectedItem is not ComboItem kind) return;
		string prop = kind.Key switch { "plant" => "plants", "zombie" => "zombies", "projectile" => "projectiles", "coin" => "coins", "grid" => "gridItems", _ => "" };
		if (mCatalog[prop] is JsonArray arr) foreach (JsonNode n in arr)
		{
			JsonObject o = n as JsonObject; if (o == null) continue;
			mCmbType.Items.Add(new ComboItem(o["key"]?.GetValue<string>() ?? "", o["label"]?.GetValue<string>() ?? ""));
		}
		if (mCmbType.Items.Count > 0) mCmbType.SelectedIndex = 0;
	}

	void FillSpells()
	{
		if (mCatalog?["spells"] is not JsonArray arr) return;
		string filter = mTxtSpellFilter?.Text?.Trim() ?? string.Empty;
		mCmbSpell.Items.Clear();
		foreach (JsonNode n in arr)
		{
			JsonObject o = n as JsonObject; if (o == null) continue;
			string id = o["key"]?.GetValue<string>() ?? "", label = o["label"]?.GetValue<string>() ?? "";
			string extra = " [" + (o["usableBy"]?.GetValue<string>() ?? "") + " / P=" + (o["power"]?.ToJsonString() ?? "") + " / " + (o["school"]?.GetValue<string>() ?? "") + "]";
			if (filter.Length > 0 && id.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 && label.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
			mCmbSpell.Items.Add(new ComboItem(id, label + extra));
		}
		if (mCmbSpell.Items.Count > 0) mCmbSpell.SelectedIndex = 0;
	}

	static object NodeValue(JsonNode n)
	{
		if (n == null) return string.Empty;
		if (n is JsonArray a) return string.Join(", ", a.Select(x => x?.ToJsonString().Trim('"') ?? ""));
		if (n is JsonObject o)
		{
			if (o.ContainsKey("spellId")) return string.Join("; ", o.Select(x => (x.Value?["name"]?.GetValue<string>() ?? x.Value?["spellId"]?.GetValue<string>() ?? "") + "(" + (x.Value?["triggers"]?.GetValue<string>() ?? x.Value?["source"]?.GetValue<string>() ?? "") + (x.Value?["interval"]?.GetValue<int>() > 0 ? "," + x.Value?["interval"]?.GetValue<int>() + "t" : "") + ")"));
			return o.ToJsonString();
		}
		try { if (n.AsValue().TryGetValue<bool>(out bool b)) return b; } catch { }
		try { if (n.AsValue().TryGetValue<long>(out long l)) return l; } catch { }
		try { if (n.AsValue().TryGetValue<double>(out double d)) return d; } catch { }
		try { return n.GetValue<string>() ?? ""; } catch { return n.ToJsonString().Trim('"'); }
	}

	async Task RefreshSnapshotAsync(bool manual)
	{
		if (mClient == null || mBusy) return;
		mBusy = true;
		try
		{
			JsonObject r = await mClient.RequestAsync(new JsonObject { ["op"] = "snapshot" });
			if (r == null || !(r["ok"]?.GetValue<bool>() ?? false)) { if (manual) mLblCounts.Text = "快照失败：" + (r?["error"]?.GetValue<string>() ?? "无响应"); return; }
			mSnapshot = r;
			if (!(r["attached"]?.GetValue<bool>() ?? false))
			{
				mLblCounts.Text = "游戏已连接，但当前未在棋盘：" + (r["message"]?.GetValue<string>() ?? "");
				foreach (DataTable dt in mTables.Values) dt.Rows.Clear();
				return;
			}
			JsonObject b = r["board"] as JsonObject;
			mLblCounts.Text = $"PID {mClient.Pid} | 棋盘 {b?["columns"]}×{b?["rows"]} | 植物 {r["counts"]?["plants"]} 僵尸 {r["counts"]?["zombies"]} 子弹 {r["counts"]?["projectiles"]} 金币 {r["counts"]?["coins"]} 格子物品 {r["counts"]?["gridItems"]} 绑定 {r["counts"]?["bindings"]} | 阳光 {b?["sun"]} 金币 {b?["coins"]} 波次 {b?["wave"]} 倍速 {b?["speed"]} | F8捕获游戏鼠标";
			if (!mUpdating) { mNumSun.Value = Clamp(mNumSun, Convert.ToDecimal(NodeValue(b?["sun"] ?? 0))); mNumCoins.Value = Clamp(mNumCoins, Convert.ToDecimal(NodeValue(b?["coins"] ?? 0))); mNumSpeed.Value = Clamp(mNumSpeed, Convert.ToDecimal(NodeValue(b?["speed"] ?? 1))); mChkPreventPause.Checked = b?["preventPause"]?.GetValue<bool>() ?? false; }
			PopulateTables(r);
			UpdateInspector();
		}
		catch (Exception ex)
		{
			mLblCounts.Text = "连接中断：" + ex.Message;
			mLblConn.Text = "未连接"; mLblConn.ForeColor = Color.Firebrick; try { mClient.Dispose(); } catch { } mClient = null;
		}
		finally { mBusy = false; }
	}
	static decimal Clamp(NumericUpDown n, decimal v) { return Math.Max(n.Minimum, Math.Min(n.Maximum, v)); }

	void PopulateTables(JsonObject r)
	{
		mUpdating = true;
		try
		{
			foreach (var kv in mTables)
			{
				DataTable dt = kv.Value; dt.Rows.Clear();
				if (r[kv.Key] is JsonArray arr)
					foreach (JsonNode n in arr)
					{
						JsonObject o = n as JsonObject; if (o == null) continue;
						DataRow row = dt.NewRow();
						foreach (DataColumn c in dt.Columns) row[c.ColumnName] = NodeValue(o[c.ColumnName]);
						dt.Rows.Add(row);
					}
			}
			foreach (var kv in mGrids)
			{
				if (kv.Key == "allBindings") continue;
				DataGridView g = kv.Value;
				if (mSelectedHandle.Length == 0) { g.ClearSelection(); continue; }
				bool found = false;
				foreach (DataGridViewRow row in g.Rows)
				{
					if (string.Equals(Convert.ToString(row.Cells["handle"].Value), mSelectedHandle, StringComparison.Ordinal)) { row.Selected = true; found = true; break; }
				}
				if (!found) g.ClearSelection();
			}
		}
		finally { mUpdating = false; }
	}

	void OnRowSelected(string key, DataGridView g)
	{
		if (mUpdating) return;
		if (g.SelectedRows.Count == 0) return;
		if (!g.Columns.Contains("handle")) return;
		DataGridViewRow row = g.SelectedRows[0];
		object handleValue = row.Cells["handle"].Value;
		if (handleValue == null || handleValue == DBNull.Value) return;
		string h = Convert.ToString(handleValue) ?? "";
		if (h.Length == 0) return;
		mSelectedHandle = h; mSelectedKind = key;
		mLblSelected.Text = "已选择 " + HandleLabel(key) + "  " + h + "  " + Convert.ToString(row.Cells[1].Value);
		if (mLblBindTarget != null) mLblBindTarget.Text = mSelectedKind + " : " + Convert.ToString(row.Cells[1].Value);
		UpdateInspector();
	}
	string HandleLabel(string key) { return key switch { "plants" => "植物", "zombies" => "僵尸", "projectiles" => "子弹", "coins" => "金币/阳光", "gridItems" => "格子物品", _ => key }; }

	JsonObject FindSelectedObject()
	{
		if (mSnapshot == null || mSelectedHandle.Length == 0) return null;
		string prop = mSelectedKind switch { "plants" => "plants", "zombies" => "zombies", "projectiles" => "projectiles", "coins" => "coins", "gridItems" => "gridItems", _ => "" };
		if (mSnapshot[prop] is JsonArray arr) foreach (JsonNode n in arr) { if (n is JsonObject o && string.Equals(o["handle"]?.GetValue<string>(), mSelectedHandle, StringComparison.Ordinal)) return o; }
		return null;
	}

	HashSet<string> EditableFields(string kind)
	{
		return kind switch
		{
			"plants" => new HashSet<string> { "health", "maxHealth", "row", "col", "x", "y", "asleep", "charmed", "form", "launchCounter" },
			"zombies" => new HashSet<string> { "health", "maxHealth", "row", "x", "y", "velocityX", "helmHealth", "helmMaxHealth", "chilled", "buttered", "frozen", "mindControlled" },
			"projectiles" => new HashSet<string> { "x", "y", "row", "velocityX", "velocityY", "velocityZ", "age", "damageFlags", "dead" },
			"coins" => new HashSet<string> { "x", "y", "velocityX", "velocityY" },
			"gridItems" => new HashSet<string> { "x", "y", "row", "col", "counter", "state", "transparent" },
			_ => new HashSet<string>()
		};
	}

	void UpdateInspector()
	{
		if (mInspector == null) return;
		JsonObject o = FindSelectedObject();
		if (o == null) { if (mSelectedHandle.Length == 0) { mInspector.Rows.Clear(); } return; }
		mInspector.Rows.Clear();
		HashSet<string> editable = EditableFields(mSelectedKind);
		foreach (KeyValuePair<string, JsonNode> kv in o)
		{
			string val = Convert.ToString(NodeValue(kv.Value)) ?? "";
			int idx = mInspector.Rows.Add(kv.Key, val);
			DataGridViewRow row = mInspector.Rows[idx];
			if (!editable.Contains(kv.Key)) { row.Cells["value"].ReadOnly = true; row.DefaultCellStyle.ForeColor = Color.DimGray; }
			else { row.Cells["value"].Style.BackColor = Color.FromArgb(255, 252, 225); row.Cells["value"].Style.ForeColor = Color.Black; }
		}
		mInspector.ClearSelection();
	}

	async Task ApplyInspectorAsync()
	{
		if (mClient == null || mSelectedHandle.Length == 0) { mLblCounts.Text = "请先选择对象"; return; }
		HashSet<string> editable = EditableFields(mSelectedKind);
		JsonObject fields = new JsonObject();
		HashSet<string> bools = new HashSet<string> { "asleep", "charmed", "mindControlled", "dead" };
		HashSet<string> floats = new HashSet<string> { "x", "y", "velocityX", "velocityY", "velocityZ" };
		if (mInspector.IsCurrentCellInEditMode) mInspector.EndEdit();
		foreach (DataGridViewRow row in mInspector.Rows)
		{
			string k = Convert.ToString(row.Cells["prop"].Value) ?? "";
			if (!editable.Contains(k)) continue;
			string v = Convert.ToString(row.Cells["value"].Value)?.Trim() ?? "";
			if (bools.Contains(k))
			{
				bool bv = v.Equals("1") || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("是", StringComparison.OrdinalIgnoreCase) || v.Equals("True", StringComparison.OrdinalIgnoreCase);
				fields[k] = bv;
			}
			else if (floats.Contains(k))
			{
				if (!float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float fv)) { mLblCounts.Text = "字段 " + k + " 不是有效小数：" + v; return; }
				fields[k] = fv;
			}
			else
			{
				if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iv)) { mLblCounts.Text = "字段 " + k + " 不是有效整数：" + v; return; }
				fields[k] = iv;
			}
		}
		if (fields.Count == 0) { mLblCounts.Text = "没有可修改字段"; return; }
		JsonObject r = await ClientOpAsync(new JsonObject { ["op"] = "modify", ["handle"] = mSelectedHandle, ["fields"] = fields });
		if (r != null && (r["ok"]?.GetValue<bool>() ?? false)) await RefreshSnapshotAsync(false);
	}

	async Task RemoveSelectedAsync()
	{
		if (mClient == null || mSelectedHandle.Length == 0) { mLblCounts.Text = "请先选择对象"; return; }
		if (!Confirm("确认移除选中的 " + mSelectedHandle + " ？")) return;
		JsonObject r = await ClientOpAsync(new JsonObject { ["op"] = "remove", ["handle"] = mSelectedHandle });
		if (r != null && (r["ok"]?.GetValue<bool>() ?? false)) { mSelectedHandle = string.Empty; mLblSelected.Text = "未选择对象"; await RefreshSnapshotAsync(false); }
	}

	async Task BindSelectedAsync()
	{
		if (mClient == null) { mLblCounts.Text = "未连接游戏"; return; }
		if (mSelectedHandle.Length == 0) { mLblCounts.Text = "请先在监视页选择一个对象"; return; }
		if (mCmbSpell.SelectedItem is not ComboItem spell) { mLblCounts.Text = "请选择法术"; return; }
		await ClientOpAsync(new JsonObject { ["op"] = "bind", ["handle"] = mSelectedHandle, ["spell"] = spell.Key, ["interval"] = (int)mNumInterval.Value });
		await RefreshSnapshotAsync(false);
	}
	async Task UnbindSelectedAsync()
	{
		if (mClient == null || mSelectedHandle.Length == 0) { mLblCounts.Text = "请先选择对象"; return; }
		await ClientOpAsync(new JsonObject { ["op"] = "unbind", ["handle"] = mSelectedHandle });
		await RefreshSnapshotAsync(false);
	}

	async Task DoPlaceAsync(bool useXY)
	{
		if (mClient == null) { mLblCounts.Text = "未连接游戏"; return; }
		if (mCmbKind.SelectedItem is not ComboItem kind || mCmbType.SelectedItem is not ComboItem type) { mLblCounts.Text = "请选择类别和类型"; return; }
		JsonObject req = new JsonObject { ["op"] = "place", ["kind"] = kind.Key, ["type"] = type.Key, ["row"] = (int)mNumRow.Value, ["col"] = (int)mNumCol.Value, ["useXY"] = useXY, ["x"] = (float)mNumX.Value, ["y"] = (float)mNumY.Value };
		if (kind.Key == "zombie" && type.Key.StartsWith("arch:")) req["mode"] = "archetype";
		if (kind.Key == "projectile") { req["vx"] = (float)mNumVx.Value; req["vy"] = (float)mNumVy.Value; req["vz"] = (float)mNumVz.Value; }
		await ClientOpAsync(req);
		await RefreshSnapshotAsync(false);
	}

	async Task ApplyBoardAsync()
	{
		if (mClient == null) { mLblCounts.Text = "未连接游戏"; return; }
		await ClientOpAsync(new JsonObject { ["op"] = "board", ["action"] = "set", ["sun"] = (int)mNumSun.Value, ["coins"] = (int)mNumCoins.Value, ["speed"] = (int)mNumSpeed.Value, ["preventPause"] = mChkPreventPause.Checked });
		await RefreshSnapshotAsync(false);
	}

	async Task<JsonObject> ClientOpAsync(JsonObject req)
	{
		if (mClient == null) return null;
		try
		{
			JsonObject r = await mClient.RequestAsync(req);
			bool ok = r != null && (r["ok"]?.GetValue<bool>() ?? false);
			mLblCounts.Text = ok ? (r["message"]?.GetValue<string>() ?? "操作成功") : ("操作失败：" + (r?["error"]?.GetValue<string>() ?? "无响应"));
			return r;
		}
		catch (Exception ex)
		{
			mLblCounts.Text = "操作通信失败：" + ex.Message;
			try { mClient.Dispose(); } catch { } mClient = null; mLblConn.Text = "未连接"; mLblConn.ForeColor = Color.Firebrick;
			return null;
		}
	}

	// ===================== 游戏鼠标拾取 =====================
	Process GameProcess()
	{
		if (mClient == null) return null;
		try { Process p = Process.GetProcessById(mClient.Pid); if (p.HasExited) return null; p.Refresh(); return p; } catch { return null; }
	}

	bool mHoverBusy;
	async Task HoverPreviewAsync()
	{
		if (mClient == null || mBusy || mHoverBusy) return;
		Process p = GameProcess();
		if (p == null || p.MainWindowHandle == IntPtr.Zero || GetForegroundWindow() != p.MainWindowHandle) return;
		mHoverBusy = true;
		try
		{
			if (!GetCursorPos(out POINT pt)) return;
			POINT cp = pt; if (!ScreenToClient(p.MainWindowHandle, ref cp)) return;
			if (!GetClientRect(p.MainWindowHandle, out RECT cr)) return;
			TrainerClient client = mClient;
			if (client == null) return;
			JsonObject r = await client.RequestAsync(new JsonObject { ["op"] = "point", ["clientX"] = cp.X, ["clientY"] = cp.Y, ["clientWidth"] = cr.Right - cr.Left, ["clientHeight"] = cr.Bottom - cr.Top });
			if (r != null && (r["ok"]?.GetValue<bool>() ?? false))
			{
				bool inside = r["inside"]?.GetValue<bool>() ?? false;
				mLblPreview.Text = $"鼠标预览（物理 {cp.X},{cp.Y} / {cr.Right - cr.Left}×{cr.Bottom - cr.Top} → 逻辑 {r["logicalX"]},{r["logicalY"]}）→ {(inside ? "格 行" + r["row"] + " 列" + r["col"] : "棋盘外")} | 设计坐标 X={Convert.ToDouble(NodeValue(r["designX"])):0.#}, Y={Convert.ToDouble(NodeValue(r["designY"])):0.#}";
				mLblPreview.ForeColor = inside ? Color.FromArgb(20, 120, 70) : Color.Firebrick;
				mHoverRow = r["row"]?.GetValue<int>() ?? -1; mHoverCol = r["col"]?.GetValue<int>() ?? -1; mHoverX = (float)Convert.ToDouble(NodeValue(r["designX"])); mHoverY = (float)Convert.ToDouble(NodeValue(r["designY"])); mHoverInside = inside;
			}
		}
		catch { }
		finally { mHoverBusy = false; }
	}
	int mHoverRow = -1, mHoverCol = -1; float mHoverX, mHoverY; bool mHoverInside;

	async Task CaptureGameMouseAsync(bool fromHotkey)
	{
		if (mClient == null) { if (!fromHotkey) mLblCounts.Text = "未连接游戏"; return; }
		Process p = GameProcess();
		if (p == null || p.MainWindowHandle == IntPtr.Zero || GetForegroundWindow() != p.MainWindowHandle)
		{
			if (!fromHotkey) mLblCounts.Text = "请先把游戏窗口切到前台，再把鼠标移到游戏内按 F8 或点击捕获。";
			else { try { this.WindowState = FormWindowState.Normal; this.Activate(); mLblCounts.Text = "F8 捕获失败：当前前台不是已连接的游戏窗口。请先切换到游戏。"; } catch { } }
			return;
		}
		try
		{
			GetCursorPos(out POINT pt); POINT cp = pt; ScreenToClient(p.MainWindowHandle, ref cp);
			if (!GetClientRect(p.MainWindowHandle, out RECT cr)) return;
			TrainerClient client = mClient;
			if (client == null) return;
			JsonObject r = await client.RequestAsync(new JsonObject { ["op"] = "point", ["clientX"] = cp.X, ["clientY"] = cp.Y, ["clientWidth"] = cr.Right - cr.Left, ["clientHeight"] = cr.Bottom - cr.Top });
			if (r == null || !(r["ok"]?.GetValue<bool>() ?? false)) return;
			bool inside = r["inside"]?.GetValue<bool>() ?? false;
			int row = r["row"]?.GetValue<int>() ?? 0, col = r["col"]?.GetValue<int>() ?? 0;
			float dx = (float)Convert.ToDouble(NodeValue(r["designX"])), dy = (float)Convert.ToDouble(NodeValue(r["designY"]));
			mHoverRow = row; mHoverCol = col; mHoverX = dx; mHoverY = dy; mHoverInside = inside;
			void ApplyCapture()
			{
				if (inside)
				{
					mNumRow.Value = Clamp(mNumRow, Math.Max(mNumRow.Minimum, Math.Min(mNumRow.Maximum, row)));
					mNumCol.Value = Clamp(mNumCol, Math.Max(mNumCol.Minimum, Math.Min(mNumCol.Maximum, col)));
				}
				mNumX.Value = Clamp(mNumX, (decimal)dx); mNumY.Value = Clamp(mNumY, (decimal)dy);
				mLblCounts.Text = inside ? $"已捕获游戏鼠标：格 行{row} 列{col}；设计坐标 X={dx:0.#}, Y={dy:0.#}。可直接点击按坐标放置（或按格子放置）。" : $"鼠标在棋盘外：设计坐标 X={dx:0.#}, Y={dy:0.#}";
			}
			ApplyCapture();
		}
		catch (Exception ex) { if (!fromHotkey) mLblCounts.Text = "捕获失败：" + ex.Message; }
	}
}
