using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Lawn.Modding;
using MagicEdition.Spells;
using Sexy;
using Sexy.TodLib;

namespace MagicEdition.Gameplay
{
	public enum MagicBookMode { Browse, Select, Release }

	/// <summary>图鉴风格法术界面：图鉴背景、顶部派系卡槽横滑、法术小游戏按钮翻页/滑动、右侧图鉴详情；浏览/选择/释放三模式；无局内底栏，改右下角释放入口与选卡界面入口。</summary>
	public static class MagicUI
	{
		internal const int BookW = 780, BookH = 520;
		internal const int SchoolX = 48, SchoolY = 36, SchoolH = 60, SchoolGap = 8, SchoolBtnW = 100;
		internal static int SchoolViewW { get { return BookW - SchoolX - 48; } }
		internal const int SplitCols = 3, SplitBtnW = 126, SplitBtnH = 110, SplitGapX = 10, SplitGapY = 8, SplitGridX = 30, SplitTop = 114;
		internal const int ReleaseCols = 6, ReleaseBtnW = 116, ReleaseBtnH = 112, ReleaseGapX = 8, ReleaseGapY = 8, ReleaseGridX = 22, ReleaseTop = 114;
		internal const int RightX = 446, RightY = 120, RightW = 316;
		internal const string ChooseButtonArtFile = "choose_button_bg.png";
		internal const string ChooseButtonArtId = "magic_edition:choose_button_bg";
		internal const string AlmanacBgImage = "IMAGE_ALMANAC_CLAY_TABLET";
		internal const string AlmanacOutlineImage = "IMAGE_ALMANAC_ROUNDED_OUTLINE";
		internal const string AlmanacPaperImage = "IMAGE_ALMANAC_PAPER";

		private static ModPanel sBook;
		private static ModCustomWidget sBookWidget;
		private static ModCustomWidget sFx, sToast, sChooserButton, sReleaseButton;
		private static ModKeyBinding sKey, sEscKey;
		private static bool sInitialized;
		private static MagicBookMode sMode = MagicBookMode.Browse;
		private static string sSelectedSchoolId = string.Empty;
		private static string sSelectedSpellId = string.Empty;
		private static int sSchoolScroll, sSpellScroll, sDetailScroll;
		private static int sDragSlider; // 1/2/3 scrollbar; 4 school-content drag, 5 spell-content drag, 6 detail-content drag
		private static bool sDragMoved; private static int sDragStartX, sDragStartY, sDragStartScroll;
		/// <summary>左下角「专属」弹窗中的五个勾选位：植物专属/僵尸专属/玩家专属/特殊专属/非专有。</summary>
		private static int sFilterMask;
		private static readonly string[] FilterLabels = { "植物专属", "僵尸专属", "玩家专属", "特殊专属", "非专有" };
		private static readonly int[] FilterBits = { 1, 2, 4, 8, 16 };
		// 排序状态：默认 解锁在前 / 字母正序 / 专属排序（优先专属，其次字母）。
		private static bool sSortUnlockedFirst = true, sSortAlphaAsc = true, sSortExclusiveFirst = true;
		private static ModPopupMenuHandle sFilterPopup, sSortPopup;
		// ---- 释放模式手动选定目标 ----
		private static bool sTargeting;
		private static string sTargetSpellId = string.Empty;
		private static int sTargetHoverX, sTargetHoverY;
		private static ModCustomWidget sTargetOverlay;
		private static long sSchoolBarUntil, sSpellBarUntil, sDetailBarUntil;
		private const int BarHoldMs = 900;
		private static bool sSuppressClick;
		internal const int ContentTop = 120, DetailBodyTopOffset = 170, DetailLineH = 22, DetailBottomPad = 8, FilterAreaH = 44;
		internal static int CurrentBookH { get { return sBookWidget != null && sBookWidget.Rect.Height > 0 ? sBookWidget.Rect.Height : (sBook != null && sBook.Rect.Height > 0 ? sBook.Rect.Height : BookH); } }
		/// <summary>内容区高度随实际逻辑屏幕高度自适应，避免面板超出窗口上下边缘。</summary>
		internal static int ContentH { get { return Math.Max(180, CurrentBookH - ContentTop - 20); } }
		internal static int RightH { get { return ContentH; } }
		internal static int GridViewportH { get { return Math.Max(140, ContentH - FilterAreaH); } }
		internal static int DetailBodyHeight { get { return Math.Max(96, RightH - DetailBodyTopOffset - 16); } }
		/// <summary>面板高度：不超过逻辑屏幕高度减 8；无头/未初始化时保持设计高度 520。</summary>
		internal static int ComputeBookHeight()
		{
			int sh = ModDrawApi.ScreenHeight;
			int h = sh > 0 ? Math.Min(BookH, sh - 8) : BookH;
			return Math.Max(430, h);
		}
		private static int sHoverX = -9999, sHoverY = -9999;
		private static string sMessage = string.Empty;
		private static long sMessageUntil;
		private static readonly List<string> sWinUnlockNotices = new List<string>();
		/// <summary>释放法术按钮的世界层绘制 Id（在植物/僵尸之前绘制，点击仍由 UI 透明控件接收）。</summary>
		internal const string ReleaseButtonWorldDrawId = "magic_release_button_world";
		private static bool sChooserArtTried, sChooserArtOk;
		internal static object TestBoardOverride;
		private static bool sTestSeedChooser;
		private static ModUIRect sTestChooserRect;
		internal static void SetTestContext(object testBoard, bool seedChooser, ModUIRect chooserRect)
		{
			TestBoardOverride = testBoard; sTestSeedChooser = seedChooser; sTestChooserRect = chooserRect;
		}
		private static bool HasBoardContext { get { return (TestBoardOverride ?? ModDebugApi.CurrentBoard) != null; } }
		private static object CurrentBoardRaw { get { return TestBoardOverride ?? ModDebugApi.CurrentBoard; } }
		/// <summary>逻辑虚拟屏宽高（800x480）；无头/未初始化时回退 800x480，避免 Math.Max(600) 之类把按钮推到屏幕外。</summary>
		internal static int SafeScreenWidth { get { int w = ModDrawApi.ScreenWidth; return w > 0 ? w : 800; } }
		internal static int SafeScreenHeight { get { int h = ModDrawApi.ScreenHeight; return h > 0 ? h : 480; } }

		private static SexyColor C(int r, int g, int b, int a = 255) { return new SexyColor(r, g, b, a); }
		private static readonly SexyColor ClayInk = C(255, 239, 196);
		private static readonly SexyColor ClayMuted = C(230, 205, 166);
		private static readonly SexyColor Gold = C(255, 225, 132);
		private static readonly SexyColor Cyan = C(126, 230, 255);
		private static readonly SexyColor PaperInk = C(62, 39, 25);
		private static readonly SexyColor PaperMuted = C(112, 82, 56);
		private static readonly SexyColor PaperRed = C(148, 48, 36);
		private static readonly SexyColor PaperGreen = C(38, 112, 58);
		private static readonly SexyColor PaperBlue = C(36, 82, 136);
		private static readonly SexyColor Good = C(108, 228, 150);
		private static readonly SexyColor Warn = C(255, 150, 120);

		// ================= 生命周期 =================
		public static void Initialize()
		{
			if (sInitialized) return;
			sInitialized = true;
			try
			{
				ModUIApi.RegisterTheme(new ModUITheme { Id = "almanac_arcane", Name = "图鉴 · 奥术", PanelBackground = C(42, 28, 22, 250), PanelTitle = Gold, Surface = C(55, 39, 30, 245), SurfaceHover = C(76, 55, 40, 250), Border = C(185, 148, 96), BorderHover = Gold, Accent = C(156, 114, 255), Text = C(255, 242, 214), TextMuted = C(208, 184, 150), CornerRadius = 6 });
				try { ModUIApi.SetTheme("magic_edition:almanac_arcane"); } catch { }
			}
			catch { }
			try { sKey = ModUIApi.RegisterKeyBinding(new ModKeyBindingSpec { Id = "toggle_spell_album", KeyCode = 'B', Priority = 20, Description = "魔法版法术图鉴/释放", Callback = delegate { if (sTargeting) { CancelTargeting(); return true; } ToggleBook(); return true; } }); } catch (Exception ex) { SpellLogger.Warn("key binding failed: " + ex.Message); }
			try { sEscKey = ModUIApi.RegisterKeyBinding(new ModKeyBindingSpec { Id = "cancel_spell_target", KeyCode = 27, Priority = 60, Description = "取消法术选点", Callback = delegate { if (ModUIApi.IsPopupMenuOpen) { ModUIApi.ClosePopupMenus(); return true; } if (!sTargeting) return false; CancelTargeting(); return true; } }); } catch { }
			try { ModMenuRegistry.RegisterItem("magic_edition.open_book", "魔法版 · 法术图鉴", OpenDefaultBook, ModMenuScope.Menu); } catch (Exception ex) { SpellLogger.Warn("menu item failed: " + ex.Message); }
			try
			{
				// 法术选择入口的背景图：用户后续只需把图片放到 <mod>/art/images/choose_button_bg.png；未提供时使用内置占位绘制。
				if (!sChooserArtTried)
				{
					sChooserArtTried = true;
					try
					{
						string artFile = Path.Combine(MagicContent.ModDirectory ?? string.Empty, "art", "images", ChooseButtonArtFile);
						if (File.Exists(artFile))
						{
							ModArtRegistry.RegisterArt(new ModArtDefinition { Id = "choose_button_bg", Name = "法术选择入口按钮背景", Path = ChooseButtonArtFile, FrameCount = 1 });
							sChooserArtOk = true;
						}
					}
					catch (Exception ex) { SpellLogger.Warn("choose button art not registered: " + ex.Message); sChooserArtOk = false; }
				}
			}
			catch { }
			try
			{
				// 两个入口按钮绘制顺序提前（低 ZOrder 先画），让提示/选点等其它 MOD 浮层始终位于其上；
				// 同时由 UpdateGameChrome 与绘制回调共同按原生界面状态隐藏，避免盖住主菜单/对话框。
				sFx = AddGlobal("magic_fx_overlay", 900, false, false, DrawWorldFx);
				sToast = AddGlobal("magic_toast", 3000, false, false, DrawToast);
				sChooserButton = AddGlobal("magic_choose_button", 200, true, true, DrawChooserButton);
				if (sChooserButton != null) sChooserButton.OnClick = delegate(ModCustomWidget c, ModUIPointerEvent e) { OpenBook(MagicBookMode.Select); };
				// 释放法术按钮：视觉移到关卡内世界层（BeforePlants，早于植物/僵尸绘制），
				// 这里保留一个透明点击控件接收点击，避免被植物/僵尸遮挡视野。
				sReleaseButton = AddGlobal("magic_release_button", 150, true, true, null);
				if (sReleaseButton != null) sReleaseButton.OnClick = delegate(ModCustomWidget c, ModUIPointerEvent e) { OpenBook(MagicBookMode.Release); };
				sTargetOverlay = AddGlobal("magic_target_overlay", 5000, true, true, DrawTargetOverlay);
				if (sTargetOverlay != null)
				{
					sTargetOverlay.Visible = false;
					sTargetOverlay.OnClick = delegate(ModCustomWidget c, ModUIPointerEvent e) { OnTargetClick(e.X, e.Y); };
					sTargetOverlay.OnRightClick = delegate(ModCustomWidget c, ModUIPointerEvent e) { CancelTargeting(); };
				}
			}
			catch (Exception ex) { SpellLogger.Warn("UI overlays init failed: " + ex.Message); }
			// 法术世界特效与释放法术按钮都注册到关卡内渲染顺序，位于植物、僵尸、子弹等场上对象之前；
			// 通关解锁法术已改走 ModAwardRegistry 统一奖励界面，不再在菜单上弹提示。
			try { ModWorldRenderOrderApi.Register(WorldSpellFxDrawId, ModWorldRenderLayer.BeforePlants, DrawWorldSpellFx); } catch (Exception ex) { SpellLogger.Warn("world fx layer register failed: " + ex.Message); }
			try { ModWorldRenderOrderApi.Register(ReleaseButtonWorldDrawId, ModWorldRenderLayer.BeforePlants, DrawReleaseButtonWorld); } catch (Exception ex) { SpellLogger.Warn("release button world layer register failed: " + ex.Message); }
			UpdateGameChrome();
			if (MagicProfileStore.IsReadOnly) Notify("档案读取失败，原档已保留。请解除占用或恢复备份后重载。");
		}

		/// <summary>世界特效回调的本地 Id（完整 Id 为 owner:spell_world_fx）。</summary>
		internal const string WorldSpellFxDrawId = "spell_world_fx";

		private static ModCustomWidget AddGlobal(string id, int zOrder, bool enabled, bool defaultHit, Action<ModCustomWidget, ModDrawContext> draw)
		{
			ModCustomWidget w = new ModCustomWidget
			{
				Id = id, Rect = new ModUIRect(0, 0, 1, 1), ZOrder = zOrder, Enabled = enabled, Focusable = enabled, Visible = enabled, ClipToPanel = false, OnDraw = draw
			};
			if (!defaultHit) w.HitTest = delegate(ModCustomWidget cw, int x, int y) { return false; };
			return ModUIApi.AddCustomWidget(w);
		}

		public static void Shutdown()
		{
			if (!sInitialized) return;
			sInitialized = false;
			ModUIApi.ClosePopupMenus(); sFilterPopup = null; sSortPopup = null;
			try { CloseBookInternal(); } catch { }
			try { if (sChooserButton != null) ModUIApi.RemoveWidget(sChooserButton.Handle); } catch { }
			try { if (sReleaseButton != null) ModUIApi.RemoveWidget(sReleaseButton.Handle); } catch { }
			try { if (sFx != null) ModUIApi.RemoveWidget(sFx.Handle); } catch { }
			try { if (sToast != null) ModUIApi.RemoveWidget(sToast.Handle); } catch { }
			try { if (sTargetOverlay != null) ModUIApi.RemoveWidget(sTargetOverlay.Handle); } catch { }
			sFx = sToast = sChooserButton = sReleaseButton = sTargetOverlay = null;
			sTargeting = false; sTargetSpellId = string.Empty; sFilterMask = 0; sSortUnlockedFirst = true; sSortAlphaAsc = true; sSortExclusiveFirst = true;
			sBook = null; sBookWidget = null; sDragSlider = 0; sSuppressClick = false; sMessage = string.Empty;
			try { if (sKey != null) ModUIApi.UnregisterKeyBinding(sKey.Id); } catch { }
			try { if (sEscKey != null) ModUIApi.UnregisterKeyBinding(sEscKey.Id); } catch { }
			try { ModMenuRegistry.UnregisterItem("magic_edition.open_book"); } catch { }
			try { ModUIApi.ClearWidgetsByOwner(MagicContent.Owner); } catch { }
			try { ModWorldRenderOrderApi.Unregister(WorldSpellFxDrawId); } catch { }
			try { ModWorldRenderOrderApi.Unregister(ReleaseButtonWorldDrawId); } catch { }
			sChooserArtTried = false; sChooserArtOk = false;
		}

		public static void Notify(string theMessage)
		{
			if (string.IsNullOrEmpty(theMessage)) return;
			sMessage = theMessage; sMessageUntil = Environment.TickCount + 2800;
			try { if (sToast != null) sToast.Invalidate(); } catch { }
		}

		/// <summary>取消手动选点/选目标；同时清理图鉴拖动状态。进入/离开关卡时也调用。</summary>
		public static void CancelTargeting()
		{
			bool was = sTargeting; sTargeting = false; sTargetSpellId = string.Empty; sDragSlider = 0; sDragMoved = false; sSuppressClick = false;
			try { if (sTargetOverlay != null) sTargetOverlay.Visible = false; } catch { }
			if (was && sInitialized) UpdateGameChrome();
		}
		public static void HandleLevelBoundary() { CancelTargeting(); sWinUnlockNotices.Clear(); if (IsBookOpen) CloseBookInternal(); UpdateGameChrome(); }
		/// <summary>通关时把新解锁法术提交到统一奖励界面：绘制用法术自身图像，文本用法术自身描述，不再在菜单上弹消息。</summary>
		internal static void EnqueueWinUnlocks(IEnumerable<SpellDefinition> defs)
		{
			sWinUnlockNotices.Clear();
			if (defs == null) return;
			foreach (SpellDefinition def in defs)
			{
				if (def == null || string.IsNullOrEmpty(def.Id)) continue;
				SpellDefinition captured = def;
				sWinUnlockNotices.Add(string.IsNullOrEmpty(captured.Description) ? captured.Name : captured.Description);
				try
				{
					ModAwardRegistry.Submit(new ModAwardSpec
					{
						Id = "unlock:" + captured.Id,
						Title = string.IsNullOrEmpty(captured.Name) ? captured.Id : captured.Name,
						Description = captured.Description ?? string.Empty,
						Category = ModAwardCategory.Other,
						Priority = 100,
						Draw = delegate(ModDrawContext d, ModUIRect r) { MagicSpellArtResolver.Draw(captured, r, d, false); }
					});
				}
				catch (Exception ex) { SpellLogger.Warn("submit spell unlock award failed: " + ex.Message); }
			}
		}
		internal static string[] WinUnlockNoticesForTests { get { return sWinUnlockNotices.ToArray(); } }
		internal static void ClearWinUnlocks() { sWinUnlockNotices.Clear(); }
		internal static void DrawWinUnlockNoticesForTests(ModDrawContext d) { }
		/// <summary>解锁法术已改走统一奖励界面，不再在菜单右上角/关卡菜单下方弹消息。</summary>
		internal static bool ShouldShowWinUnlockNotices(object board) { return false; }
		internal static ModUIRect[] ComputeWinUnlockNoticeRects(object board, int count) { return new ModUIRect[0]; }
		private static void DrawWinUnlockNotices(ModDrawContext d) { }

		// ================= 模式入口 =================
		public static bool IsBookOpen { get { return sBook != null && ModUIApi.IsPanelAlive(sBook.Handle) && sBook.Visible; } }
		public static MagicBookMode CurrentMode { get { return sMode; } }
		public static bool IsInGameContext { get { return HasBoardContext && !IsSeedChooserOpen(); } }

		public static void OpenDefaultBook()
		{
			if (IsBookOpen) { CloseBook(); return; }
			if (IsSeedChooserOpen()) OpenBook(MagicBookMode.Select);
			else if (IsInGameContext) OpenBook(MagicBookMode.Release);
			else OpenBook(MagicBookMode.Browse);
		}
		public static void ToggleBook() { OpenDefaultBook(); }

		public static void OpenBook(MagicBookMode mode)
		{
			if (!sInitialized) return;
			if (sTargeting) { sTargeting = false; sTargetSpellId = string.Empty; }
			if (mode == MagicBookMode.Release && !IsInGameContext && !HasBoardContext) mode = MagicBookMode.Browse;
			CloseBookPopups();
			sMode = mode;
			if (sBook != null && ModUIApi.IsPanelAlive(sBook.Handle))
			{
				sBook.Visible = true; sBook.PauseGame = true;
				if (mode == MagicBookMode.Browse || mode == MagicBookMode.Select) EnsureSelection();
				SyncGlobalOverlays();
				InvalidateBook();
				return;
			}
			sSelectedSpellId = string.Empty; sSpellScroll = 0; sDetailScroll = 0; sSchoolScroll = ClampSchoolScroll(sSchoolScroll);
			sSchoolBarUntil = sSpellBarUntil = sDetailBarUntil = 0;
			if (mode == MagicBookMode.Browse || mode == MagicBookMode.Select) EnsureSelection();
			int bookH = ComputeBookHeight();
			try
			{
				sBook = ModUIApi.AddPanel(new ModPanelSpec
				{
					Id = "magic_album", Title = "", Width = BookW, Height = bookH, Anchor = ModUIAnchor.Center, Modal = true, PauseGame = true, Draggable = false,
					CloseOnEscape = true, CloseOnBack = true, Lifecycle = ModUILifecycle.Persistent, VisibleIn = ModUIVisibility.Always, CacheToRenderTarget = false,
					OnClose = delegate(ModPanel p) { CloseBookPopups(); sBook = null; sBookWidget = null; sDragSlider = 0; sSuppressClick = false; sSchoolBarUntil = sSpellBarUntil = sDetailBarUntil = 0; UpdateGameChrome(); }
				});
				if (sBook == null) return;
				sBookWidget = new ModCustomWidget
				{
					Id = "magic_album_content", Rect = new ModUIRect(0, 0, BookW, bookH), Focusable = true, ClipToPanel = true,
					OnDraw = DrawBook, OnClick = OnBookClick, OnPointerDown = OnBookPointerDown, OnPointerMove = OnBookPointerMove, OnPointerUp = OnBookPointerUp,
					OnHoverEnter = OnBookHoverEnter, OnHoverLeave = OnBookHoverLeave, OnWheel = OnBookWheel
				};
				ModUIApi.AddCustomWidget(sBook.Handle, sBookWidget);
				SyncGlobalOverlays();
			}
			catch (Exception ex)
			{
				SpellLogger.Warn("OpenBook failed: " + ex.Message);
				sBook = null; sBookWidget = null; UpdateGameChrome();
			}
		}

		public static void CloseBook() { if (IsBookOpen) CloseBookInternal(); }
		private static void CloseBookInternal()
		{
			sWrappedDetails.Clear();
			ModPanel p = sBook;
			CloseBookPopups();
			sBook = null; sBookWidget = null; sDragSlider = 0; sSuppressClick = false; sSchoolBarUntil = sSpellBarUntil = sDetailBarUntil = 0;
			if (p != null) { try { p.PauseGame = false; if (ModUIApi.IsPanelAlive(p.Handle)) ModUIApi.RemovePanel(p.Handle); } catch { } }
			UpdateGameChrome();
		}

		private static void SetMode(MagicBookMode mode)
		{
			if (!IsBookOpen) return;
			if (mode == MagicBookMode.Release && !IsInGameContext) return;
			sMode = mode; sSpellScroll = 0; sDetailScroll = 0; sDragSlider = 0; sSpellBarUntil = 0; sDetailBarUntil = 0;
			try { sBook.PauseGame = true; } catch { }
			if (mode == MagicBookMode.Browse || mode == MagicBookMode.Select) EnsureSelection();
			InvalidateBook();
		}

		private static void InvalidateBook()
		{
			try { if (sBookWidget != null) sBookWidget.Invalidate(); } catch { }
		}
		private static void CloseBookPopups() { try { ModUIApi.ClosePopupMenus(); } catch { } sFilterPopup = null; sSortPopup = null; }

		// ================= 数据与选择 =================
		/// <summary>浏览页面只渲染「至少遇到过一个该派系法术」的派系；其它模式仅过滤空派系/隐藏载体。</summary>
		private static SpellSchool[] GetVisibleSchools() => VisibleSchools(MagicSpellCatalog.All());
		private static SpellSchool[] VisibleSchools(SpellDefinition[] all)
		{
			bool browseOnly = sMode == MagicBookMode.Browse;
			MagicProfile profile = MagicProfileStore.Current;
			var visible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var d in all)
				if (d != null && !d.HiddenFromBook && (!browseOnly || IsSpellEncountered(d, profile)))
					visible.Add(SpellSchoolRegistry.NormalizeId(d.SchoolId));
			return SpellSchoolRegistry.All().Where(s => s != null && visible.Contains(SpellSchoolRegistry.NormalizeId(s.Id))).ToArray();
		}

		/// <summary>玩家是否遇到过该法术：已解锁，或曾在实际对局中遇见过（含敌方/特殊法术）。</summary>
		internal static bool IsSpellEncountered(SpellDefinition theDef, MagicProfile theProfile)
		{
			if (theDef == null || theProfile == null) return false;
			if (theProfile.EncounteredSpells != null && theProfile.EncounteredSpells.Contains(theDef.Id, StringComparer.OrdinalIgnoreCase)) return true;
			return theProfile.IsUnlocked(theDef);
		}
		private static SpellDefinition[] GetSchoolItems(string schoolId) => SchoolItems(schoolId, MagicSpellCatalog.All());
		private static SpellDefinition[] SchoolItems(string schoolId, SpellDefinition[] catalog)
		{
			object ruleBoard = CurrentBoardRaw;
			IEnumerable<SpellDefinition> q = catalog.Where(d => d != null && d.IsActive && !d.HiddenFromBook);
			// 释放界面取消按学院分类：同一页面直接列出本关全部可用法术（关卡规则优先，否则玩家带入配置）。
			if (sMode == MagicBookMode.Release) q = q.Where(d => MagicLevelLoadout.IsAvailable(ruleBoard, d));
			else
			{
				if (sMode == MagicBookMode.Select) q = q.Where(d => !d.FusionOnly); // 选卡候选池排除仅能通过合成获得的产物
				string normalizedId = SpellSchoolRegistry.NormalizeId(schoolId);
				q = q.Where(d => string.Equals(SpellSchoolRegistry.NormalizeId(d.SchoolId), normalizedId, StringComparison.OrdinalIgnoreCase));
			}
			return SortSpells(q.Where(d => FilterMatches(d))).ToArray();
		}
		/// <summary>释放模式列表：按运行时可用法术 Id 顺序映射（保留重复项，使占多个槽位的合成产物按槽位数重复绘制卡片）。</summary>
		private static SpellDefinition[] GetReleaseItems()
		{
			object ruleBoard = CurrentBoardRaw;
			string[] ids = MagicLevelLoadout.GetAvailableSpellIds(ruleBoard);
			List<SpellDefinition> list = new List<SpellDefinition>(ids.Length);
			for (int i = 0; i < ids.Length; i++)
			{
				SpellDefinition d = MagicSpellCatalog.Get(ids[i]);
				if (d != null && !d.HiddenFromBook && FilterMatches(d)) list.Add(d);
			}
			return list.ToArray();
		}
		private static SpellDefinition[] GetCurrentItems() { return sMode == MagicBookMode.Release ? GetReleaseItems() : GetSchoolItems(sSelectedSchoolId); }
		/// <summary>排序：解锁在前/后 →（专属排序开启时）专属优先 → 字母正/倒序 → Id 稳定兜底。</summary>
		private static List<SpellDefinition> SortSpells(IEnumerable<SpellDefinition> source)
		{
			MagicProfile p = MagicProfileStore.Current;
			List<SpellDefinition> list = source.ToList();
			list.Sort(delegate(SpellDefinition a, SpellDefinition b)
			{
				int ua = p.IsUnlocked(a) ? 0 : 1, ub = p.IsUnlocked(b) ? 0 : 1;
				if (!sSortUnlockedFirst) { ua = 1 - ua; ub = 1 - ub; }
				if (ua != ub) return ua.CompareTo(ub);
				if (sSortExclusiveFirst) { int ea = (int)a.Exclusivity, eb = (int)b.Exclusivity; if (ea != eb) return ea.CompareTo(eb); }
				int c = string.Compare(a.Name ?? a.Id ?? string.Empty, b.Name ?? b.Id ?? string.Empty, StringComparison.OrdinalIgnoreCase);
				if (!sSortAlphaAsc) c = -c;
				if (c != 0) return c;
				int idc = string.Compare(a.Id ?? string.Empty, b.Id ?? string.Empty, StringComparison.OrdinalIgnoreCase);
				return sSortAlphaAsc ? idc : -idc;
			});
			return list;
		}
		private static bool FilterMatches(SpellDefinition d)
		{
			if (sFilterMask == 0) return true;
			int bit = 1 << (int)d.Exclusivity;
			return (sFilterMask & bit) != 0;
		}
		private static void EnsureReleaseSchool()
		{
			// 释放界面取消学院分组，无需维护选中学院。
		}
		private static void EnsureSelection()
		{
			SpellSchool[] schools = GetVisibleSchools();
			if (schools.Length == 0) { sSelectedSchoolId = string.Empty; sSelectedSpellId = string.Empty; return; }
			if (string.IsNullOrEmpty(sSelectedSchoolId) || !schools.Any(s => string.Equals(s.Id, sSelectedSchoolId, StringComparison.OrdinalIgnoreCase))) sSelectedSchoolId = schools[0].Id;
			SpellDefinition[] items = GetCurrentItems();
			if (string.IsNullOrEmpty(sSelectedSpellId) || !items.Any(d => string.Equals(d.Id, sSelectedSpellId, StringComparison.OrdinalIgnoreCase))) { sSelectedSpellId = items.Length > 0 ? items[0].Id : string.Empty; sDetailScroll = 0; sDetailBarUntil = 0; }
		}
		private static int SpellContentHeight(int itemCount, int cols, int btnH, int gapY)
		{
			if (itemCount <= 0) return 0; int rows = (itemCount + cols - 1) / cols;
			return rows * btnH + Math.Max(0, rows - 1) * gapY;
		}
		private static void GetSpellGridMetrics(out int cols, out int btnW, out int btnH, out int gapX, out int gapY, out int gridX, out int top)
		{
			cols = sMode == MagicBookMode.Release ? ReleaseCols : SplitCols;
			btnW = sMode == MagicBookMode.Release ? ReleaseBtnW : SplitBtnW;
			btnH = sMode == MagicBookMode.Release ? ReleaseBtnH : SplitBtnH;
			gapX = sMode == MagicBookMode.Release ? ReleaseGapX : SplitGapX;
			gapY = sMode == MagicBookMode.Release ? ReleaseGapY : SplitGapY;
			gridX = sMode == MagicBookMode.Release ? ReleaseGridX : SplitGridX;
			top = sMode == MagicBookMode.Release ? ReleaseTop : SplitTop;
		}
		private static int MaxSpellScroll()
		{
			SpellDefinition[] items = GetCurrentItems();
			int cols, btnW, btnH, gapX, gapY, gridX, top; GetSpellGridMetrics(out cols, out btnW, out btnH, out gapX, out gapY, out gridX, out top);
			return Math.Max(0, SpellContentHeight(items.Length, cols, btnH, gapY) - GridViewportH);
		}
		private static void ClampSpellScroll() { sSpellScroll = Math.Max(0, Math.Min(MaxSpellScroll(), sSpellScroll)); }
		private static ModUIRect GetSpellScrollTrackRect(int ox, int oy)
		{
			return sMode == MagicBookMode.Release ? new ModUIRect(ox + BookW - 16, oy + ContentTop, 8, GridViewportH) : new ModUIRect(ox + 434, oy + ContentTop, 8, GridViewportH);
		}
		private static int ClampSchoolScroll(int value) { return Math.Max(0, Math.Min(MaxSchoolScroll(), value)); }
		private static int MaxSchoolScroll()
		{
			int n = GetVisibleSchools().Length; int total = n * SchoolBtnW + Math.Max(0, n - 1) * SchoolGap;
			return Math.Max(0, total - SchoolViewW);
		}

		// ================= 全局入口按钮/状态 =================
		private static string sDiagLast;
		// 状态刷新和绘制交替执行，分别去重，避免画面不变时反复拼接并写入同两条日志。
		private readonly record struct ChromeDiagnostic(
			bool Hidden, bool Targeting, bool HasBoard, bool Current, int ScreenW, int ScreenH,
			bool Chooser, bool Finished, bool Award, bool Play, bool Release, bool ChooserButton,
			(int X, int Y, int Width, int Height)? ReleaseRect, int ChooserX, int ChooserY);
		private static ChromeDiagnostic? sLastChrome;
		private static (int X, int Y, int Width, int Height, bool Book)? sLastDraw;

		private static void TraceChrome(bool hidden, bool chooser = false, bool finished = false,
			bool award = false, bool play = false, ModUIRect chooseRect = default)
		{
			bool release = !hidden && sReleaseButton != null && sReleaseButton.Visible;
			if (!release) sLastDraw = null;
			var r = !hidden ? sReleaseButton?.Rect : null;
			var state = new ChromeDiagnostic(hidden, sTargeting, HasBoardContext, ModDebugApi.CurrentBoard != null,
				SafeScreenWidth, SafeScreenHeight, chooser, finished, award, play, release,
				!hidden && sChooserButton != null && sChooserButton.Visible,
				r is { } rect ? (rect.X, rect.Y, rect.Width, rect.Height) : null,
				chooser ? chooseRect.X : 0, chooser ? chooseRect.Y : 0);
			if (state == sLastChrome) return;
			sLastChrome = state;
			if (hidden)
			{
				Diag($"chrome hidden=true book={hidden} targeting={state.Targeting} hasBoard={state.HasBoard} cur={state.Current} sw={state.ScreenW} sh={state.ScreenH}");
				return;
			}
			string relRect = state.ReleaseRect is { } rr ? $"{rr.X},{rr.Y},{rr.Width},{rr.Height}" : "null";
			string chooserRect = chooser ? $"{state.ChooserX},{state.ChooserY}" : "-";
			Diag($"chrome hidden=false chooser={chooser} hasBoard={state.HasBoard} finished={finished} award={award} cur={state.Current} targeting={state.Targeting} play={play} rel={release} relRect={relRect} sw={state.ScreenW} sh={state.ScreenH} chooserRect={chooserRect} chooserBtn={state.ChooserButton}");
		}

		internal static void Diag(string s)
		{
			if (s == sDiagLast) return; sDiagLast = s;
			try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "magic_ui_diag.log"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + s + Environment.NewLine); } catch { }
		}
		public static void UpdateGameChrome()
		{
			if (!sInitialized) return;
			if (sBookWidget != null)
			{
				long nowTick = Environment.TickCount;
				bool invalidate = false;
				if (sDragSlider != 1 && sSchoolBarUntil != 0 && nowTick >= sSchoolBarUntil) { sSchoolBarUntil = 0; invalidate = true; }
				if (sDragSlider != 2 && sSpellBarUntil != 0 && nowTick >= sSpellBarUntil) { sSpellBarUntil = 0; invalidate = true; }
				if (sDragSlider != 3 && sDetailBarUntil != 0 && nowTick >= sDetailBarUntil) { sDetailBarUntil = 0; invalidate = true; }
				if (invalidate) { try { sBookWidget.Invalidate(); } catch { } }
			}
			bool hidden = IsBookOpen;
			// 通关淡出/奖励界面：MOD 全局覆盖层在原生界面之后绘制，必须让位给原生奖励渲染，
			// 否则右下角按钮/提示会盖在通关奖励卡片上（并且不能再响应点击）。
			object rawBoard = ModDebugApi.CurrentBoard ?? TestBoardOverride;
			bool awardShowing = rawBoard != null && ModNativeWorldApi.IsAwardScreenShowing(rawBoard);
			bool levelFinished = rawBoard != null && (awardShowing || ModNativeWorldApi.IsLevelComplete(rawBoard));
			if (levelFinished && sTargeting)
			{
				sTargeting = false; sTargetSpellId = string.Empty; sDragSlider = 0; sDragMoved = false; sSuppressClick = false;
				try { if (sTargetOverlay != null) sTargetOverlay.Visible = false; } catch { }
			}
			try { if (sFx != null) sFx.Visible = !hidden && !awardShowing; } catch { }
			try { if (sToast != null) sToast.Visible = !hidden && !awardShowing; } catch { }
			try
			{
				if (sTargetOverlay != null)
				{
					if (sTargeting && !hidden)
					{
						int px, py; ModUIApi.TryGetPointerPosition(out px, out py);
						if (px != sTargetHoverX || py != sTargetHoverY) { sTargetHoverX = px; sTargetHoverY = py; sTargetOverlay.Invalidate(); }
						sTargetOverlay.Rect = new ModUIRect(0, 0, SafeScreenWidth, SafeScreenHeight);
						sTargetOverlay.Visible = true;
					}
					else sTargetOverlay.Visible = false;
				}
			}
			catch { }
			if (hidden)
			{
				try { if (sChooserButton != null) sChooserButton.Visible = false; } catch { }
				try { if (sReleaseButton != null) sReleaseButton.Visible = false; } catch { }
				TraceChrome(true);
				return;
			}
			ModUIRect chooseRect = default(ModUIRect);
			bool blocked = NativeUiBlocksChrome();
			bool chooser = !blocked && TryGetSeedChooserButtonRect(out chooseRect);
			if (sChooserButton != null)
			{
				sChooserButton.Visible = chooser && !sTargeting && !levelFinished;
				if (chooser) sChooserButton.Rect = chooseRect;
			}
			bool levelSceneAllowed = ModUIApi.TestLevelSceneOverride.HasValue
				? ModUIApi.TestLevelSceneOverride.Value
				: (TestBoardOverride != null || sTestSeedChooser || ModUIApi.IsLevelScene());
			bool play = !blocked && !chooser && HasBoardContext && !levelFinished
				&& levelSceneAllowed
				&& IsBoardPlayable(CurrentBoardRaw) && HasCastableSpell(CurrentBoardRaw);
			if (sReleaseButton != null)
			{
				sReleaseButton.Visible = play && !sTargeting;
				if (play) sReleaseButton.Rect = ComputeReleaseButtonRect();
			}
			TraceChrome(false, chooser, levelFinished, awardShowing, play, chooseRect);
		}
		private static void SyncGlobalOverlays() { UpdateGameChrome(); }

		private static bool IsSeedChooserOpen() { ModUIRect r; return TryGetSeedChooserButtonRect(out r); }

		private static object GetMember(object o, string name)
		{
			if (o == null) return null;
			Type t = o.GetType();
			for (Type c = t; c != null; c = c.BaseType)
			{
				FieldInfo f = c.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				if (f != null) return f.GetValue(o);
				PropertyInfo p = c.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				if (p != null && p.CanRead) return p.GetValue(o, null);
			}
			return null;
		}
		private static int ToInt(object v, int fallback) { try { return v == null ? fallback : Convert.ToInt32(v); } catch { return fallback; } }
		/// <summary>
		/// 原生界面是否处于遮挡状态（主菜单/标题、原版对话框、暂停菜单、关卡淡出等）。
		/// MOD 浮层统一在原生 UI 之后绘制，无法靠 ZOrder 被原生界面盖住，必须先自行隐藏；
		/// 无头自检上下文（TestBoardOverride / sTestSeedChooser）跳过此检测，保持既有断言行为。
		/// </summary>
		private static bool NativeUiBlocksChrome()
		{
			if (TestBoardOverride != null || sTestSeedChooser) return false;
			try
			{
				Assembly lawn = typeof(ModDebugApi).Assembly;
				Type gsv = lawn.GetType("Sexy.GlobalStaticVars", false) ?? lawn.GetType("Lawn.GlobalStaticVars", false);
				FieldInfo appField = gsv != null ? gsv.GetField("gSexyAppBase", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) : null;
				object app = appField != null ? appField.GetValue(null) : null;
				if (app == null) return true;
				if (GetMember(app, "mGameSelector") != null || GetMember(app, "mTitleScreen") != null) return true;
				object wm = GetMember(app, "mWidgetManager");
				if (GetMember(wm, "mBaseModalWidget") != null) return true;
				MethodInfo countMethod = app.GetType().GetMethod("GetDialogCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				if (countMethod != null && ToInt(countMethod.Invoke(app, null), 1) > 0) return true;
				object board = ModDebugApi.CurrentBoard;
				if (board == null) return true;
				object paused = GetMember(board, "mPaused");
				if (paused is bool && (bool)paused) return true;
				if (ToInt(GetMember(board, "mBoardFadeOutCounter"), -1) >= 0) return true;
				return false;
			}
			catch { return true; }
		}

		/// <summary>
		/// 是否已进入关卡可操作阶段：原生场景必须是 SCENE_PLAYING（过场动画、Ready Set Plant、选卡、通关/奖励界面均不是），
		/// 且棋盘按钮可交互（无暂停/对话框/淡出/疯狂戴夫对话）。无头自检上下文跳过原生检测以保持既有断言。
		/// </summary>
		private static bool IsBoardPlayable(object board)
		{
			if (TestBoardOverride != null || sTestSeedChooser) return true;
			if (board == null) return false;
			try
			{
				Assembly lawn = typeof(ModDebugApi).Assembly;
				Type gsv = lawn.GetType("Sexy.GlobalStaticVars", false) ?? lawn.GetType("Lawn.GlobalStaticVars", false);
				FieldInfo appField = gsv != null ? gsv.GetField("gSexyAppBase", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) : null;
				object app = appField != null ? appField.GetValue(null) : null;
				if (app == null) return false;
				object scene = GetMember(app, "mGameScene");
				if (scene == null || !string.Equals(scene.ToString(), "SCENE_PLAYING", StringComparison.Ordinal)) return false;
				MethodInfo canInteract = board.GetType().GetMethod("CanInteractWithBoardButtons", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
				if (canInteract != null)
				{
					object allowed = canInteract.Invoke(board, null);
					if (!(allowed is bool && (bool)allowed)) return false;
				}
				return true;
			}
			catch { return false; }
		}

		/// <summary>本关是否存在至少一个可释放法术（关卡规则优先，其次玩家携带配置；未解锁法术不计入）。</summary>
		private static bool HasCastableSpell(object board)
		{
			try
			{
				string[] ids = MagicLevelLoadout.GetAvailableSpellIds(board);
				if (ids == null || ids.Length == 0) return false;
				MagicProfile profile = MagicProfileStore.Current;
				for (int i = 0; i < ids.Length; i++)
				{
					SpellDefinition def = MagicSpellCatalog.Get(ids[i]);
					if (def == null || def.HiddenFromBook) continue;
					if (!def.IsUsableBy(SpellUsageFlags.Player)) continue;
					if (profile.IsUnlocked(def) || MagicLevelLoadout.IsUnlockedFor(board, def)) return true;
				}
			}
			catch { }
			return false;
		}

		/// <summary>反射读取原版选卡界面模仿者按钮的实际布局，将「法术选择」入口放在其正下方；无头/未打开时返回 false。</summary>
		private static bool TryGetSeedChooserButtonRect(out ModUIRect theRect)
		{
			theRect = default(ModUIRect);
			try
			{
				if (sTestSeedChooser) { theRect = sTestChooserRect; return true; }
				Assembly lawn = typeof(ModDebugApi).Assembly;
				Type gsv = lawn.GetType("Sexy.GlobalStaticVars", false) ?? lawn.GetType("Lawn.GlobalStaticVars", false);
				FieldInfo appField = gsv != null ? gsv.GetField("gSexyAppBase", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) : null;
				object app = appField != null ? appField.GetValue(null) : null;
				if (app == null) return false;
				object chooser = GetMember(app, "mSeedChooserScreen");
				if (chooser == null) return false;
				// mSeedChooserScreen 在对局中仍会保留（仅移出屏幕），必须检查真实可见状态，避免把关卡内误判成仍在选卡、从而隐藏释放按钮。
				object mouseVisible = GetMember(chooser, "mMouseVisible");
				if (!(mouseVisible is bool) || !(bool)mouseVisible) return false;
				object imit = GetMember(chooser, "mImitaterButton");
				if (imit == null) return false;
				int bx = ToInt(GetMember(imit, "mX"), 0), by = ToInt(GetMember(imit, "mY"), 0), bw = ToInt(GetMember(imit, "mWidth"), 81), bh = ToInt(GetMember(imit, "mHeight"), 52);
				int cx = ToInt(GetMember(chooser, "mX"), 0), cy = ToInt(GetMember(chooser, "mY"), 0);
				if (cy > 150 || cy < -150) return false; // 选卡界面滑出过渡中不放置覆盖按钮
				int w = Math.Max(112, bw), h = 40;
				theRect = new ModUIRect(cx + bx - (w - bw) / 2, cy + by + bh + 5, w, h);
				return true;
			}
			catch { return false; }
		}

		/// <summary>原生阳光槽的屏幕矩形（反射 Constants/AtlasResources/SeedBank；无头或资源未加载时按 800x480 横屏回退）。</summary>
		internal static ModUIRect GetSunBankRect()
		{
			int sunX = 95, sunY = 0, sunW = 95, sunH = 29;
			try
			{
				Assembly lawn = typeof(ModDebugApi).Assembly;
				Type constants = lawn.GetType("Sexy.Generic.Constants", false);
				FieldInfo posField = constants != null ? constants.GetField("UISunBankPositionX", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) : null;
				if (posField != null) sunX = ToInt(posField.GetValue(null), 95);
				// DrawSun 在 Board 坐标系内以 UISunBankPositionX - correction 绘制，Board 自身偏移 +correction，故屏幕 X 即 UISunBankPositionX；
				// 卡槽栏滑出/滑入期间 mX 会水平偏移，正常对局为 0。
				object seedBank = GetMember(CurrentBoardRaw, "mSeedBank");
				if (seedBank != null) sunX += ToInt(GetMember(seedBank, "mX"), 0);
				Type atlas = lawn.GetType("AtlasResources", false);
				FieldInfo imgField = atlas != null ? atlas.GetField("IMAGE_DAN_SUNBANK", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) : null;
				object img = imgField != null ? imgField.GetValue(null) : null;
				if (img != null)
				{
					int iw = ToInt(GetMember(img, "mWidth"), 0), ih = ToInt(GetMember(img, "mHeight"), 0);
					if (iw <= 0 || ih <= 0)
					{
						MethodInfo gw = img.GetType().GetMethod("GetWidth", Type.EmptyTypes);
						MethodInfo gh = img.GetType().GetMethod("GetHeight", Type.EmptyTypes);
						iw = gw != null ? ToInt(gw.Invoke(img, null), 0) : 0;
						ih = gh != null ? ToInt(gh.Invoke(img, null), 0) : 0;
					}
					if (iw > 0 && ih > 0) { sunW = iw; sunH = ih; }
				}
			}
			catch { }
			return new ModUIRect(sunX, sunY, sunW, sunH);
		}

		/// <summary>原生钱袋（Board.DrawUICoinBank）的屏幕矩形；即使钱袋未显示也返回其显示位置，作为释放按钮默认锚点。</summary>
		internal static ModUIRect GetCoinBankRect()
		{
			int x = 110, y = 430, w = 96, h = 44;
			try
			{
				Assembly lawn = typeof(ModDebugApi).Assembly;
				Type constants = lawn.GetType("Sexy.Generic.Constants", false);
				FieldInfo posField = constants != null ? constants.GetField("UICoinBankPosition", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) : null;
				object pos = posField != null ? posField.GetValue(null) : null;
				int px = pos != null ? ToInt(GetMember(pos, "X"), 110) : 110;
				int py = pos != null ? ToInt(GetMember(pos, "Y"), 479) : 479;

				Type atlas = lawn.GetType("AtlasResources", false);
				FieldInfo imgField = atlas != null ? atlas.GetField("IMAGE_COINBANK", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic) : null;
				object img = imgField != null ? imgField.GetValue(null) : null;
				if (img != null)
				{
					int iw = ToInt(GetMember(img, "mWidth"), 0), ih = ToInt(GetMember(img, "mHeight"), 0);
					if (iw <= 0 || ih <= 0)
					{
						MethodInfo gw = img.GetType().GetMethod("GetWidth", Type.EmptyTypes);
						MethodInfo gh = img.GetType().GetMethod("GetHeight", Type.EmptyTypes);
						iw = gw != null ? ToInt(gw.Invoke(img, null), 0) : 0;
						ih = gh != null ? ToInt(gh.Invoke(img, null), 0) : 0;
					}
					if (iw > 0 && ih > 0) { w = iw; h = ih; }
				}

				int boardX = ToInt(GetMember(CurrentBoardRaw, "mX"), 0);
				int boardY = ToInt(GetMember(CurrentBoardRaw, "mY"), 0);
				x = px + boardX;
				y = py - h - 1 + boardY;

				object app = GetMember(CurrentBoardRaw, "mApp");
				if (app != null)
				{
					MethodInfo slot = app.GetType().GetMethod("IsSlotMachineLevel", Type.EmptyTypes);
					if (slot != null)
					{
						object slotRes = slot.Invoke(app, null);
						if (slotRes is bool && (bool)slotRes) x -= 50;
					}
					string mode = Convert.ToString(GetMember(app, "mGameMode"));
					string dave = Convert.ToString(GetMember(app, "mCrazyDaveState"));
					if (mode == "GAMEMODE_CHALLENGE_ZEN_GARDEN") x = 450;
					else if (dave != "CRAZY_DAVE_OFF") x = 150;
				}
			}
			catch { }
			return new ModUIRect(x, y, w, h);
		}

		/// <summary>钱袋当前是否正在绘制（与 Board.DrawUICoinBank 条件一致）。</summary>
		internal static bool IsCoinBankVisible()
		{
			try
			{
				if (ToInt(GetMember(CurrentBoardRaw, "mCoinBankFadeCount"), 0) <= 0) return false;
				object app = GetMember(CurrentBoardRaw, "mApp");
				if (app == null) return false;
				string scene = Convert.ToString(GetMember(app, "mGameScene"));
				string dave = Convert.ToString(GetMember(app, "mCrazyDaveState"));
				return scene == "SCENE_PLAYING" || dave != "CRAZY_DAVE_OFF";
			}
			catch { return false; }
		}

		/// <summary>释放法术按钮锚定原生钱袋位置：未显示钱时落在钱袋显示位，显示钱时自动右移到钱袋右侧。</summary>
		internal static ModUIRect ComputeReleaseButtonRect()
		{
			const int bw = 88, bh = 34, gap = 5;
			ModUIRect coin = GetCoinBankRect();
			int x = IsCoinBankVisible() ? coin.Right + gap : coin.X;
			int y = coin.Y + (coin.Height - bh) / 2;
			int sw = SafeScreenWidth, sh = SafeScreenHeight;
			x = Math.Max(4, Math.Min(x, sw - bw - 4));
			y = Math.Max(4, Math.Min(y, sh - bh - 4));
			return new ModUIRect(x, y, bw, bh);
		}

		// ================= 全局按钮/提示绘制 =================
		private static void DrawChooserButton(ModCustomWidget w, ModDrawContext d)
		{
			if (!w.Visible || NativeUiBlocksChrome()) return;
			ModUIRect r = w.Rect;
			bool art = false;
			try { if (sChooserArtOk) art = ModDrawApi.DrawImageStretched(ChooseButtonArtId, r.X, r.Y, r.Width, r.Height); } catch { art = false; }
			if (!art)
			{
				// 占位绘制：用户提供 art/images/choose_button_bg.png 后自动替换整张背景。
				ModUIPaint.RoundedRect(r, 8, new SexyColor(46, 34, 68, 238));
				ModUIPaint.RoundedOutline(r, 8, new SexyColor(214, 178, 104), 2);
				ModUIPaint.Circle(r.X + 19, r.Y + r.Height / 2, 12, new SexyColor(116, 82, 184, 230));
				ModDrawApi.DrawText("✦", r.X + 19, r.Y + 10, C(255, 238, 180), DrawStringJustification.DS_ALIGN_CENTER);
			}
			ModDrawApi.DrawTextOutlined(art ? "法术选择" : "法术选择", r.X + r.Width / 2 + 9, r.Y + 11, C(255, 244, 214), DrawStringJustification.DS_ALIGN_CENTER);
		}

		/// <summary>关卡内世界层（BeforePlants）绘制释放法术按钮：早于植物、僵尸等对象绘制，不遮挡场上单位。</summary>
		private static void DrawReleaseButtonWorld(ModDrawContext d)
		{
			if (sReleaseButton == null || !sReleaseButton.Visible || IsBookOpen || NativeUiBlocksChrome()) return;
			DrawReleaseButtonVisual(sReleaseButton.Rect, sReleaseButton.IsHovered || sReleaseButton.IsPressed);
		}

		private static void DrawReleaseButton(ModCustomWidget w, ModDrawContext d)
		{
			// 视觉已交由世界层 BeforePlants 绘制，此处仅保留透明点击命中区域。
		}

		private static void DrawReleaseButtonVisual(ModUIRect r, bool hov)
		{
			var draw = (r.X, r.Y, r.Width, r.Height, Book: IsBookOpen);
			if (sLastDraw is not { } previous || previous != draw)
			{
				sLastDraw = draw;
				Diag($"drawReleaseButton rect={r.X},{r.Y},{r.Width},{r.Height} book={draw.Book}");
			}
			ModUIPaint.Shadow(r, 4, 80);
			ModUIPaint.RoundedRect(r, 7, hov ? C(88, 60, 146, 252) : C(56, 39, 100, 246));
			ModUIPaint.RoundedOutline(r, 7, hov ? Gold : C(208, 174, 110), 2);
			int ty = r.Y + (r.Height - 18) / 2;
			if (r.Width < 76)
			{
				ModDrawApi.DrawText("✦", r.X + 11, ty, Gold, DrawStringJustification.DS_ALIGN_CENTER, 0.9f);
				ModDrawApi.DrawText("法术", r.X + r.Width / 2 + 7, ty, C(255, 244, 218), DrawStringJustification.DS_ALIGN_CENTER);
			}
			else
			{
				ModDrawApi.DrawText("✦", r.X + 14, ty, Gold, DrawStringJustification.DS_ALIGN_CENTER, 0.95f);
				ModDrawApi.DrawText("释放法术", r.X + r.Width / 2 + 6, ty, C(255, 244, 218), DrawStringJustification.DS_ALIGN_CENTER);
			}
		}

		private static void DrawToast(ModCustomWidget w, ModDrawContext d)
		{
			if (string.IsNullOrEmpty(sMessage) || Environment.TickCount > sMessageUntil) return;
			int sw = SafeScreenWidth, sh = SafeScreenHeight;
			int tw = ModDrawApi.MeasureTextWidth(sMessage);
			int bw = Math.Min(Math.Max(200, sw - 20), tw + 40), bx = (sw - bw) / 2, by = sh - 122;
			ModUIPaint.RoundedRect(new ModUIRect(bx, by, bw, 32), 7, new SexyColor(28, 20, 20, 236));
			ModUIPaint.RoundedOutline(new ModUIRect(bx, by, bw, 32), 7, C(228, 190, 122), 1);
			ModDrawApi.DrawText(sMessage, sw / 2, by + 8, ClayInk, DrawStringJustification.DS_ALIGN_CENTER);
		}

		/// <summary>UI 层覆盖控件（sFx）：通关解锁提示已改走 ModAwardRegistry 统一奖励界面，此处不再绘制；世界法术特效在 DrawWorldSpellFx。</summary>
		private static void DrawWorldFx(ModCustomWidget w, ModDrawContext d)
		{
		}

		/// <summary>关卡内法术世界特效（注册在 ModWorldRenderLayer.BeforePlants）：按当前棋盘运行态轻量绘制毒雾、休眠陷阱、召唤阵、吟唱条、延迟火球、弹体、临时 VFX 与代码法术渲染。</summary>
		private static void DrawWorldSpellFx(ModDrawContext d)
		{
			try
			{
				object raw = ModDebugApi.CurrentBoard ?? TestBoardOverride ?? (d != null ? d.Board : null);
				if (!SpellSystem.TryGetRenderFrame(raw, out var frame)) return;
				int now = frame.Tick;
				SpellCast[] casts = frame.Casts;
				float pulse = 0.5f + 0.5f * (float)Math.Sin(now * 0.12);
				for (int i = 0; i < casts.Length; i++)
				{
					SpellCast c = casts[i]; if (c?.Definition == null || !c.IsLive || !c.Definition.IsActive) continue;
					if (c.Definition.CodeSpell != null) continue; // 代码法术由 Spell.RenderCast 自行绘制世界释放渲染
					string id = c.Definition.Id ?? string.Empty; int ax = (int)c.Aim.X, ay = (int)c.Aim.Y;
					int alpha = (int)(130 + 60 * pulse);
					if (id.EndsWith(":poison_mist", StringComparison.OrdinalIgnoreCase) && c.State == SpellCastState.Active)
					{
						ModUIPaint.Circle(ax, ay, 148, new SexyColor(74, 190, 108, (byte)(42 + 18 * pulse)));
						ModUIPaint.Circle(ax - 38, ay + 8, 92, new SexyColor(108, 220, 132, (byte)(38 + 16 * pulse)));
						ModUIPaint.Circle(ax + 46, ay - 10, 80, new SexyColor(64, 168, 98, (byte)(38 + 16 * pulse)));
						DrawFxRing(ax, ay, 156, new SexyColor(148, 240, 164, 150), 2);
						ModDrawApi.DrawTextShadow("毒雾", ax, ay - 8, new SexyColor(206, 255, 218, 210), DrawStringJustification.DS_ALIGN_CENTER);
					}
					else if (id.EndsWith(":thorn_trap", StringComparison.OrdinalIgnoreCase) && c.State == SpellCastState.Dormant)
					{
						ModUIPaint.RoundedRect(new ModUIRect(ax - 32, ay - 7, 64, 24), 8, new SexyColor(72, 48, 34, 190));
						for (int k = 0; k < 6; k++) ModDrawApi.DrawLine(ax - 27 + k * 10, ay + 12, ax - 22 + k * 10, ay - 10 - (k % 2) * 3, 3, new SexyColor(230, 172, 118, 240));
					}
					else if (id.EndsWith(":summon_circle", StringComparison.OrdinalIgnoreCase) || id.EndsWith(":raise_portal", StringComparison.OrdinalIgnoreCase))
					{
						DrawFxRing(ax, ay + 25, 52, new SexyColor(204, 142, 255, (byte)alpha), 3);
						DrawFxRing(ax, ay + 25, 36, new SexyColor(152, 98, 236, (byte)(alpha - 30)), 2);
					}
					else if (c.State == SpellCastState.Charging && c.PendingApplyAtTick < 0 && c.Definition.CastTimeTicks > 0)
					{
						float p = Math.Max(0f, Math.Min(1f, (float)(now - c.StartedTick) / Math.Max(1, c.Definition.CastTimeTicks)));
						ModUIPaint.RoundedRect(new ModUIRect(ax - 42, ay - 54, 84, 12), 5, new SexyColor(30, 20, 24, 210));
						ModUIPaint.RoundedRect(new ModUIRect(ax - 40, ay - 52, Math.Max(2, (int)(80 * p)), 8), 3, new SexyColor(255, 176, 82, 245));
						ModUIPaint.RoundedOutline(new ModUIRect(ax - 42, ay - 54, 84, 12), 5, new SexyColor(255, 224, 160), 1);
						ModDrawApi.DrawTextShadow("陨石吟唱", ax, ay - 75, new SexyColor(255, 232, 190), DrawStringJustification.DS_ALIGN_CENTER);
					}
					else if (c.IsDelayedPending)
					{
						int total = Math.Max(1, c.PendingApplyAtTick - c.StartedTick); float p = Math.Max(0f, Math.Min(1f, (float)(now - c.StartedTick) / total));
						ModUIPaint.Circle(ax, ay, 9 + (int)(4 * pulse), new SexyColor(255, 132, 52, 220));
						ModUIPaint.Circle(ax - 2, ay - 2, 5, new SexyColor(255, 224, 130, 245));
						DrawFxRing(ax, ay, 10 + (int)(p * 15), new SexyColor(255, 176, 82, 170), 2);
					}
					else if (c.ProjectileStarted)
					{
						ModUIPaint.Circle((int)c.ProjectileX, (int)c.ProjectileY, 10, new SexyColor(188, 154, 255, 235));
						ModUIPaint.Circle((int)c.ProjectileX - 2, (int)c.ProjectileY - 2, 5, new SexyColor(255, 240, 255, 245));
					}
				}
				SpellVisual[] visuals = frame.Visuals;
				for (int i = 0; i < visuals.Length; i++)
				{
					SpellVisual v = visuals[i]; if (v == null) continue;
					int left = Math.Max(0, v.ExpiresAtTick - now); float a = Math.Min(1f, left / 20f);
					SpellVfxStyle style = SpellVfxStyleRegistry.Get(v.VfxId);
					SexyColor col = style != null ? style.Color : ColorForVfx(v.VfxId); col.mAlpha = (byte)Math.Max(0, Math.Min(255, (int)(col.mAlpha * a)));
					int x = (int)v.X, y = (int)v.Y;
					int radius = style != null ? Math.Max(4, style.Radius - (int)((style.DurationTicks - left) * style.Radius / (float)Math.Max(1, style.DurationTicks))) : 24 + (int)((left % 24) * 1.2f);
					if (style != null && string.Equals(style.Shape, "glow", StringComparison.OrdinalIgnoreCase)) ModUIPaint.Circle(x, y, radius, new SexyColor(col.mRed, col.mGreen, col.mBlue, (byte)(col.mAlpha / 3)));
					DrawFxRing(x, y, radius, col, 2);
					ModUIPaint.Circle(x, y, 5, new SexyColor(col.mRed, col.mGreen, col.mBlue, (byte)(col.mAlpha / 2)));
				}
				SpellSystem.RenderCodeFrame(frame, d);
			}
			catch { }
		}
		private static SexyColor ColorForVfx(string id)
		{
			SpellVfxStyle style = SpellVfxStyleRegistry.Get(id); if (style != null) return style.Color;
			string s = id ?? string.Empty;
			if (s.IndexOf("fire", StringComparison.OrdinalIgnoreCase) >= 0) return new SexyColor(255, 146, 72, 200);
			if (s.IndexOf("poison", StringComparison.OrdinalIgnoreCase) >= 0) return new SexyColor(136, 232, 150, 200);
			if (s.IndexOf("frost", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("ice", StringComparison.OrdinalIgnoreCase) >= 0) return new SexyColor(154, 228, 255, 210);
			if (s.IndexOf("sun", StringComparison.OrdinalIgnoreCase) >= 0) return new SexyColor(255, 226, 114, 210);
			if (s.IndexOf("curse", StringComparison.OrdinalIgnoreCase) >= 0) return new SexyColor(220, 138, 255, 205);
			if (s.IndexOf("storm", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("chain", StringComparison.OrdinalIgnoreCase) >= 0) return new SexyColor(255, 240, 124, 220);
			return new SexyColor(190, 160, 255, 200);
		}
		private static void DrawFxRing(int cx, int cy, int radius, SexyColor color, int thickness) { SpellPreviewPainter.DrawFxRing(cx, cy, radius, color, thickness); }

		// ================= 图鉴面板：背景与顶栏 =================
		private struct TabLayout { public ModUIRect Browse, Release, Close; public bool ShowBrowse, ShowRelease; }
		private static TabLayout GetTabLayout(int ox, int oy)
		{
			TabLayout t = new TabLayout();
			t.Close = new ModUIRect(ox + BookW - 36, oy + 9, 26, 22);
			if (IsInGameContext && sMode != MagicBookMode.Select)
			{
				t.ShowBrowse = t.ShowRelease = true;
				t.Release = new ModUIRect(t.Close.X - 6 - 62, oy + 9, 62, 22);
				t.Browse = new ModUIRect(t.Release.X - 5 - 62, oy + 9, 62, 22);
			}
			return t;
		}

		private static void DrawBook(ModCustomWidget w, ModDrawContext draw)
		{
			if (w == null) return;
			int ox = w.Rect.X, oy = w.Rect.Y, bh = w.Rect.Height;
			// 1) 图鉴背景：整张原版图鉴泥板作为界面底图，外圈叠加图鉴圆角描边。
			bool painted = false;
			try { painted = ModDrawApi.DrawAtlasImageStretched(AlmanacBgImage, ox, oy, BookW, bh); } catch { painted = false; }
			if (!painted) ModUIPaint.GradientRect(w.Rect, C(128, 90, 58), C(74, 49, 31), false);
			try { ModDrawApi.DrawAtlasImageStretched(AlmanacOutlineImage, ox - 2, oy - 2, BookW + 4, bh + 4); } catch { }
			if (!painted) ModUIPaint.RoundedOutline(w.Rect, 12, C(200, 162, 104), 2);

			// 顶部标题条
			ModUIPaint.RoundedRect(new ModUIRect(ox + 12, oy + 4, BookW - 24, 29), 7, new SexyColor(35, 23, 18, 150));
			string title = sMode == MagicBookMode.Select ? MagicLoc.Get("ui.mode.select_title", "选择带入关卡的法术") : MagicLoc.Get("app.title", "魔法版 · 法术书");
			ModDrawApi.DrawTextShadow(title, ox + 26, oy + 12, Gold, DrawStringJustification.DS_ALIGN_LEFT);
			if (sMode == MagicBookMode.Select)
			{
				MagicProfile p = MagicProfileStore.Current;
				ModDrawApi.DrawTextShadow("已选 " + p.BattleLoadout.Count + " / " + MagicProfileStore.MaxBattleSpells, ox + BookW / 2, oy + 12, ClayInk, DrawStringJustification.DS_ALIGN_CENTER);
			}
			else if (sMode == MagicBookMode.Release)
				ModDrawApi.DrawTextShadow("全部已带入法术 · 点击法术释放", ox + BookW / 2, oy + 12, ClayInk, DrawStringJustification.DS_ALIGN_CENTER);
			else
				ModDrawApi.DrawTextShadow("点击派系与条件筛选 · 点击法术查看图鉴", ox + BookW / 2, oy + 12, ClayMuted, DrawStringJustification.DS_ALIGN_CENTER);

			TabLayout tabs = GetTabLayout(ox, oy);
			if (tabs.ShowBrowse) DrawHeaderPill(tabs.Browse, MagicLoc.Get("ui.mode.browse", "浏览"), sMode == MagicBookMode.Browse);
			if (tabs.ShowRelease) DrawHeaderPill(tabs.Release, MagicLoc.Get("ui.mode.release", "释放"), sMode == MagicBookMode.Release);
			bool closeHover = HitRect(tabs.Close, sHoverX, sHoverY, 0);
			ModUIPaint.RoundedRect(tabs.Close, 5, closeHover ? C(172, 66, 58, 245) : C(84, 38, 34, 225));
			ModUIPaint.RoundedOutline(tabs.Close, 5, closeHover ? Gold : C(222, 172, 120), 1);
			ModDrawApi.DrawText("×", tabs.Close.X + tabs.Close.Width / 2, tabs.Close.Y + 1, Gold, DrawStringJustification.DS_ALIGN_CENTER);

			if (sMode == MagicBookMode.Release) DrawReleaseGrid(ox, oy);
			else
			{
				var catalog = MagicSpellCatalog.All();
				DrawSchoolRow(ox, oy, VisibleSchools(catalog));
				DrawSplitBrowse(ox, oy, draw, catalog);
			}
			DrawFilterSortBar(ox, oy);
			if (sMode == MagicBookMode.Select) DrawLoadoutOrderBar(ox, oy);

			if (!string.IsNullOrEmpty(sMessage) && Environment.TickCount <= sMessageUntil)
			{
				int tw = ModDrawApi.MeasureTextWidth(sMessage); int bw = Math.Min(BookW - 80, Math.Max(180, tw + 40));
				ModUIRect toast = new ModUIRect(ox + (BookW - bw) / 2, oy + bh - 34, bw, 26);
				ModUIPaint.RoundedRect(toast, 6, new SexyColor(30, 20, 19, 238));
				ModUIPaint.RoundedOutline(toast, 6, Gold, 1);
				ModDrawApi.DrawText(sMessage, ox + BookW / 2, toast.Y + 5, ClayInk, DrawStringJustification.DS_ALIGN_CENTER);
			}
		}

		private static void DrawHeaderPill(ModUIRect r, string label, bool selected)
		{
			bool hov = HitRect(r, sHoverX, sHoverY, 0);
			ModUIPaint.RoundedRect(r, 5, selected ? C(112, 78, 174, 248) : (hov ? C(86, 62, 104, 240) : C(48, 36, 52, 225)));
			ModUIPaint.RoundedOutline(r, 5, selected ? Gold : C(186, 150, 118, 170), selected ? 2 : 1);
			ModDrawApi.DrawText(label, r.X + r.Width / 2, r.Y + 3, selected ? Gold : ClayMuted, DrawStringJustification.DS_ALIGN_CENTER);
		}

		// ================= 顶部派系卡槽 + 横滑条 =================
		private static ModUIRect GetSchoolViewport(int ox, int oy) { return new ModUIRect(ox + SchoolX, oy + SchoolY, SchoolViewW, SchoolH); }
		private static ModUIRect GetSchoolSliderRect(int ox, int oy) { return new ModUIRect(ox + 76, oy + 100, BookW - 152, 8); }
		private static int SchoolThumbW(ModUIRect track, int count = -1)
		{
			int n = count >= 0 ? count : GetVisibleSchools().Length;
			int total = n * SchoolBtnW + Math.Max(0, n - 1) * SchoolGap;
			if (total <= SchoolViewW) return track.Width;
			return Math.Max(34, (int)((long)track.Width * SchoolViewW / Math.Max(1, total)));
		}
		private static void DrawSchoolRow(int ox, int oy, SpellSchool[] schools)
		{
			int max = Math.Max(0, schools.Length * SchoolBtnW + Math.Max(0, schools.Length - 1) * SchoolGap - SchoolViewW);
			sSchoolScroll = Math.Clamp(sSchoolScroll, 0, max);
			ModUIRect vp = GetSchoolViewport(ox, oy);
			ModDrawApi.SetClipRect(vp.X, vp.Y, vp.Width, vp.Height);
			try
			{
				for (int i = 0; i < schools.Length; i++)
				{
					SpellSchool s = schools[i];
					ModUIRect r = new ModUIRect(ox + SchoolX + i * (SchoolBtnW + SchoolGap) - sSchoolScroll, oy + SchoolY, SchoolBtnW, SchoolH);
					if (r.Right <= vp.X || r.X >= vp.Right) continue;
					SpellSchoolButtonContext ctx = new SpellSchoolButtonContext { Rect = r, Widget = sBookWidget, School = s, Selected = string.Equals(s.Id, sSelectedSchoolId, StringComparison.OrdinalIgnoreCase), Hovered = HitRect(r, sHoverX, sHoverY, 0), Index = i };
					try
					{
						if (s.RenderButton != null) s.RenderButton(ctx); else DrawFallbackSchoolButton(ctx);
					}
					catch (Exception ex) { SpellLogger.Warn("school renderer failed for " + s.Id + ": " + ex.Message); DrawFallbackSchoolButton(ctx); }
				}
			}
			finally { ModDrawApi.ClearClipRect(); }
			// 横滑条：模仿原版图鉴，白色半透明，不滑动时自动隐藏（仅滚动/拖动后短暂出现）。
			ModUIRect track = GetSchoolSliderRect(ox, oy);
			float progress = max > 0 ? (float)sSchoolScroll / max : 0f;
			bool active = max > 0 && (sDragSlider == 1 || Environment.TickCount < sSchoolBarUntil);
			if (active)
			{
				float frac = (float)SchoolThumbW(track, schools.Length) / Math.Max(1, track.Width);
				DrawAlmanacScrollbar(track, progress, frac, false);
			}
		}
		private static void DrawFallbackSchoolButton(SpellSchoolButtonContext ctx)
		{
			ModUIRect r = ctx.Rect;
			ModUIPaint.RoundedRect(r, 7, ctx.Selected ? C(76, 58, 112, 248) : C(46, 36, 48, 238));
			ModUIPaint.RoundedOutline(r, 7, ctx.Selected ? Gold : C(150, 124, 106), ctx.Selected ? 2 : 1);
			ModDrawApi.DrawText("✦ " + (ctx.School != null ? ctx.School.Name : "派系"), r.X + r.Width / 2, r.Y + 20, ctx.Selected ? Gold : ClayMuted, DrawStringJustification.DS_ALIGN_CENTER);
		}
		/// <summary>原版图鉴风格滚动条：白色、半透明、无时显轨道；只在滚动/拖动后短暂显示。</summary>
		private static void DrawAlmanacScrollbar(ModUIRect track, float progress, float thumbFraction, bool vertical)
		{
			progress = Math.Max(0f, Math.Min(1f, progress));
			thumbFraction = Math.Max(0.06f, Math.Min(1f, thumbFraction));
			if (vertical)
			{
				int thumbH = Math.Max(28, Math.Min(track.Height, (int)Math.Round(track.Height * thumbFraction)));
				int travel = Math.Max(0, track.Height - thumbH);
				int ty = track.Y + (int)Math.Round(travel * progress);
				ModUIRect thumb = new ModUIRect(track.X + 1, ty, Math.Max(4, track.Width - 2), thumbH);
				ModUIPaint.RoundedRect(thumb, thumb.Width / 2, new SexyColor(255, 255, 255, 128));
				ModUIPaint.RoundedRect(new ModUIRect(thumb.X + 1, thumb.Y + 4, Math.Max(1, thumb.Width - 2), Math.Max(1, thumb.Height - 8)), Math.Max(1, (thumb.Width - 2) / 2), new SexyColor(255, 255, 255, 86));
			}
			else
			{
				int thumbW = Math.Max(34, Math.Min(track.Width, (int)Math.Round(track.Width * thumbFraction)));
				int travel = Math.Max(0, track.Width - thumbW);
				int tx = track.X + (int)Math.Round(travel * progress);
				ModUIRect thumb = new ModUIRect(tx, track.Y + 1, thumbW, Math.Max(4, track.Height - 2));
				ModUIPaint.RoundedRect(thumb, thumb.Height / 2, new SexyColor(255, 255, 255, 128));
				ModUIPaint.RoundedRect(new ModUIRect(thumb.X + 5, thumb.Y + 1, Math.Max(1, thumb.Width - 10), Math.Max(1, thumb.Height - 2)), Math.Max(1, (thumb.Height - 2) / 2), new SexyColor(255, 255, 255, 86));
			}
		}

		// ================= 法术网格（连续纵向滚动，无翻页） =================
		internal static ModUIRect GetFilterButtonRect(int ox, int oy) { return new ModUIRect(ox + 24, oy + ContentTop + GridViewportH + 6, 96, 26); }
		internal static ModUIRect GetSortButtonRect(int ox, int oy) { return new ModUIRect(ox + 130, oy + ContentTop + GridViewportH + 6, 84, 26); }
		/// <summary>选卡页「已选槽位顺序条」单个槽位矩形（位于底部 专属/排序 按钮右侧空隙，不遮挡法术网格与详情区）。</summary>
		internal static ModUIRect GetLoadoutSlotRect(int ox, int oy, int index) { return new ModUIRect(ox + 222 + index * 34, oy + ContentTop + GridViewportH + 6, 32, 26); }
		/// <summary>绘制类原版选卡槽顺序条：1..MaxBattleSpells 槽按 BattleLoadout 顺序展示，点击某槽直接取消该位置法术（玩家可取消重选以调整相邻顺序）。</summary>
		private static void DrawLoadoutOrderBar(int ox, int oy)
		{
			List<string> loadout = MagicProfileStore.Current.BattleLoadout;
			int count = Math.Min(MagicProfileStore.MaxBattleSpells, loadout != null ? loadout.Count : 0);
			for (int i = 0; i < MagicProfileStore.MaxBattleSpells; i++)
			{
				ModUIRect r = GetLoadoutSlotRect(ox, oy, i);
				bool filled = i < count;
				SpellDefinition def = filled ? MagicSpellCatalog.Get(loadout[i]) : null;
				bool hover = HitRect(r, sHoverX, sHoverY, 0);
				ModUIPaint.RoundedRect(r, 5, filled ? (hover ? C(96, 62, 42, 248) : C(64, 44, 36, 236)) : C(32, 24, 28, 180));
				ModUIPaint.RoundedOutline(r, 5, hover && filled ? Gold : (filled ? C(196, 156, 96, 230) : C(120, 102, 92, 150)), filled ? 1 : 1);
				if (def != null)
				{
					SpellSchool sc = SpellSchoolRegistry.Get(def.SchoolId);
					SexyColor accent = sc != null ? sc.Accent : Gold;
					ModUIPaint.Circle(r.X + 8, r.Y + r.Height / 2, 5, new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 220));
					string nm = string.IsNullOrEmpty(def.Name) ? def.Id : def.Name;
					string shortName = nm.Substring(0, Math.Min(1, nm.Length));
					ModDrawApi.DrawText(shortName, r.X + 23, r.Y + 4, hover ? Gold : ClayInk, DrawStringJustification.DS_ALIGN_CENTER, 0.85f);
					ModDrawApi.DrawText((i + 1).ToString(), r.X + 8, r.Y - 1, C(24, 20, 18), DrawStringJustification.DS_ALIGN_CENTER, 0.62f);
				}
				else
					ModDrawApi.DrawText((i + 1).ToString(), r.X + r.Width / 2, r.Y + 5, C(150, 130, 115), DrawStringJustification.DS_ALIGN_CENTER, 0.8f);
			}
		}
		private static int ActiveFilterCount() { int n = 0; for (int i = 0; i < FilterBits.Length; i++) if ((sFilterMask & FilterBits[i]) != 0) n++; return n; }
		/// <summary>左下角只保留「专属」与「排序」两个入口；具体选项由锚定弹出列表承载，不再平铺与法术网格重叠。</summary>
		private static void DrawFilterSortBar(int ox, int oy)
		{
			ModUIRect fr = GetFilterButtonRect(ox, oy), sr = GetSortButtonRect(ox, oy);
			bool openF = ModUIApi.IsPopupMenuOpen && ModUIApi.GetActivePopupMenu() == sFilterPopup, openS = ModUIApi.IsPopupMenuOpen && ModUIApi.GetActivePopupMenu() == sSortPopup;
			DrawPopupEntryButton(fr, ActiveFilterCount() > 0 ? "专属 " + ActiveFilterCount() : "专属", openF || ActiveFilterCount() > 0);
			DrawPopupEntryButton(sr, "排序", openS || !(sSortUnlockedFirst && sSortAlphaAsc && sSortExclusiveFirst));
		}
		private static void DrawPopupEntryButton(ModUIRect r, string label, bool active)
		{
			bool hov = HitRect(r, sHoverX, sHoverY, 2);
			ModUIPaint.Shadow(r, 3, 55);
			ModUIPaint.RoundedRect(r, 6, hov ? C(88, 62, 112, 248) : (active ? C(72, 50, 96, 240) : C(48, 34, 40, 228)));
			ModUIPaint.RoundedOutline(r, 6, active || hov ? Gold : C(186, 152, 108, 220), active ? 2 : 1);
			ModDrawApi.DrawText(label, r.X + r.Width / 2 - 6, r.Y + 4, active || hov ? Gold : ClayInk, DrawStringJustification.DS_ALIGN_CENTER, 0.92f);
			int ax = r.Right - 16, ay = r.Y + r.Height / 2 - 1;
			ModDrawApi.DrawLine(ax - 4, ay - 2, ax, ay + 2, 2, active || hov ? Gold : ClayMuted);
			ModDrawApi.DrawLine(ax, ay + 2, ax + 4, ay - 2, 2, active || hov ? Gold : ClayMuted);
		}
		private static void OnFilterChanged()
		{
			sSpellScroll = 0; sDetailScroll = 0; sSpellBarUntil = 0; sDetailBarUntil = 0;
			if (sMode == MagicBookMode.Release) EnsureReleaseSchool(); else EnsureSelection();
			InvalidateBook();
		}
		private static void OnSortChanged()
		{
			sSpellScroll = 0; ClampSpellScroll();
			if (sMode == MagicBookMode.Browse || sMode == MagicBookMode.Select) EnsureSelection(); else EnsureReleaseSchool();
			InvalidateBook();
		}
		private static void OpenExclusivePopup(int ox, int oy)
		{
			ModPopupMenuSpec spec = new ModPopupMenuSpec { Id = "magic_exclusive_filter", Title = "专属", Width = 188 };
			for (int i = 0; i < FilterLabels.Length; i++)
			{
				int bit = FilterBits[i];
				spec.Items.Add(new ModPopupMenuItem
				{
					Id = "filter_" + bit, Text = FilterLabels[i], Kind = ModPopupMenuItemKind.Checkbox, Checked = (sFilterMask & bit) != 0, KeepOpen = true,
					OnInvoke = delegate(ModPopupMenuItem item) { if (item.Checked) sFilterMask |= bit; else sFilterMask &= ~bit; OnFilterChanged(); }
				});
			}
			ModUIRect b = GetFilterButtonRect(ox, oy);
			spec.X = b.X; spec.Y = Math.Max(8, b.Y - 196);
			spec.OnClosed = InvalidateBook;
			sFilterPopup = ModUIApi.OpenPopupMenu(spec);
		}
		private static void OpenSortPopup(int ox, int oy)
		{
			ModPopupMenuSpec spec = new ModPopupMenuSpec { Id = "magic_spell_sort", Title = "排序", Width = 184 };
			ModPopupMenuItem unlock = new ModPopupMenuItem { Id = "sort_unlock", Text = sSortUnlockedFirst ? "解锁在前" : "解锁在后", Kind = ModPopupMenuItemKind.Checkbox, Checked = sSortUnlockedFirst, KeepOpen = true };
			unlock.OnInvoke = delegate(ModPopupMenuItem item) { sSortUnlockedFirst = item.Checked; item.Text = sSortUnlockedFirst ? "解锁在前" : "解锁在后"; OnSortChanged(); };
			ModPopupMenuItem alpha = new ModPopupMenuItem { Id = "sort_alpha", Text = sSortAlphaAsc ? "字母正序" : "字母倒序", Kind = ModPopupMenuItemKind.Checkbox, Checked = sSortAlphaAsc, KeepOpen = true };
			alpha.OnInvoke = delegate(ModPopupMenuItem item) { sSortAlphaAsc = item.Checked; item.Text = sSortAlphaAsc ? "字母正序" : "字母倒序"; OnSortChanged(); };
			ModPopupMenuItem exclusive = new ModPopupMenuItem { Id = "sort_exclusive", Text = sSortExclusiveFirst ? "专属排序" : "正常排序", Kind = ModPopupMenuItemKind.Checkbox, Checked = sSortExclusiveFirst, KeepOpen = true };
			exclusive.OnInvoke = delegate(ModPopupMenuItem item) { sSortExclusiveFirst = item.Checked; item.Text = sSortExclusiveFirst ? "专属排序" : "正常排序"; OnSortChanged(); };
			spec.Items.Add(unlock); spec.Items.Add(alpha); spec.Items.Add(exclusive);
			ModUIRect b = GetSortButtonRect(ox, oy);
			spec.X = b.X; spec.Y = Math.Max(8, b.Y - 142);
			spec.OnClosed = InvalidateBook;
			sSortPopup = ModUIApi.OpenPopupMenu(spec);
		}
		private static void DrawSpellGrid(int ox, int oy, SpellDefinition[] items)
		{
			int cols, btnW, btnH, gapX, gapY, gridX, top; GetSpellGridMetrics(out cols, out btnW, out btnH, out gapX, out gapY, out gridX, out top);
			int contentH = SpellContentHeight(items.Length, cols, btnH, gapY);
			int viewH = GridViewportH;
			int maxScroll = Math.Max(0, contentH - viewH);
			sSpellScroll = Math.Max(0, Math.Min(maxScroll, sSpellScroll));
			if (items.Length > 0)
			{
				ModDrawApi.SetClipRect(ox + (sMode == MagicBookMode.Release ? 16 : 22), oy + top, sMode == MagicBookMode.Release ? BookW - 32 : 414, viewH);
				try
				{
					int pitch = Math.Max(1, btnH + gapY);
					int first = Math.Max(0, (sSpellScroll - btnH + pitch - 1) / pitch) * cols;
					int end = Math.Min(items.Length, (1 + (sSpellScroll + viewH) / pitch) * cols);
					for (int i = first; i < end; i++)
					{
						int col = i % cols, row = i / cols;
						int y = oy + top + row * (btnH + gapY) - sSpellScroll;
						if (y + btnH < oy + top || y > oy + top + viewH) continue;
						ModUIRect r = new ModUIRect(ox + gridX + col * (btnW + gapX), y, btnW, btnH);
						DrawSpellTile(r, items[i]);
					}
				}
				finally { ModDrawApi.ClearClipRect(); }
			}
			if (maxScroll > 0)
			{
				bool active = sDragSlider == 2 || Environment.TickCount < sSpellBarUntil;
				if (active)
				{
					ModUIRect track = GetSpellScrollTrackRect(ox, oy);
					DrawAlmanacScrollbar(track, (float)sSpellScroll / maxScroll, (float)viewH / contentH, true);
				}
			}
		}
		private static void DrawSpellTile(ModUIRect r, SpellDefinition def)
		{
			if (def == null) return;
			bool unlocked = MagicProfileStore.Current.IsUnlocked(def) || (sMode == MagicBookMode.Release && MagicLevelLoadout.IsUnlockedFor(CurrentBoardRaw, def));
			bool hover = unlocked && HitRect(r, sHoverX, sHoverY, 0);
			if (!unlocked)
			{
				// 未解锁只占位：不绘制具体图片/名称/介绍，只保留灰化的空卡槽与锁标记。
				ModUIPaint.Shadow(r, 4, 55);
				ModUIPaint.RoundedRect(r, 8, C(66, 60, 56, 230));
				ModUIPaint.RoundedOutline(r, 8, C(112, 102, 92, 220), 1);
				ModUIRect lockFrame = new ModUIRect(r.X + 6, r.Y + 6, r.Width - 12, r.Height - 39);
				ModUIPaint.RoundedRect(lockFrame, 5, C(43, 40, 39, 235));
				ModUIPaint.RoundedOutline(lockFrame, 5, C(92, 84, 76), 1);
				ModDrawApi.DrawText("?", lockFrame.X + lockFrame.Width / 2, lockFrame.Y + lockFrame.Height / 2 - 10, C(136, 126, 112), DrawStringJustification.DS_ALIGN_CENTER, 1.25f);
				ModUIPaint.RoundedRect(new ModUIRect(r.X + 7, r.Bottom - 30, r.Width - 14, 24), 4, C(54, 48, 44, 230));
				ModDrawApi.DrawText("未解锁", r.X + r.Width / 2, r.Bottom - 25, C(154, 142, 126), DrawStringJustification.DS_ALIGN_CENTER);
				return;
			}
			SpellSchool school = SpellSchoolRegistry.Get(def.SchoolId) ?? SpellSchoolRegistry.Get(def.School.ToString());
			SexyColor accent = school != null ? school.Accent : C(174, 142, 255);
			SexyColor dark = school != null ? school.AccentDark : C(66, 46, 128);
			ModUIPaint.Shadow(r, 5, 70);
			ModUIPaint.RoundedRect(r, 8, new SexyColor(Math.Min(255, dark.mRed + 14), Math.Min(255, dark.mGreen + 14), Math.Min(255, dark.mBlue + 18), 246));
			ModUIPaint.RoundedOutline(r, 8, new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 210), 1);
			ModUIRect frame = new ModUIRect(r.X + 6, r.Y + 6, r.Width - 12, r.Height - 39);
			ModUIPaint.RoundedRect(frame, 6, new SexyColor(34, 26, 36, 245));
			ModUIRect imageRect = new ModUIRect(frame.X + 3, frame.Y + 3, frame.Width - 6, frame.Height - 6);
			try { MagicSpellArtResolver.Draw(def, imageRect, null, false); }
			catch (Exception ex) { SpellLogger.Warn("tile art failed: " + ex.Message); }
			ModUIPaint.RoundedOutline(frame, 6, new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 190), 1);
			// 下方名牌（模仿图鉴小游戏按钮：上框图片、下条名字）
			ModUIRect plate = new ModUIRect(r.X + 5, r.Bottom - 30, r.Width - 10, 25);
			ModUIPaint.RoundedRect(plate, 5, new SexyColor(Math.Min(255, dark.mRed + 24), Math.Min(255, dark.mGreen + 24), Math.Min(255, dark.mBlue + 28), 250));
			ModUIPaint.RoundedOutline(plate, 5, new SexyColor(accent.mRed, accent.mGreen, accent.mBlue, 190), 1);
			string name = def.Name ?? string.Empty;
			int maxChars = Math.Max(4, (plate.Width - 12) / 16);
			if (name.Length > maxChars) name = name.Substring(0, Math.Max(1, maxChars - 1)) + "…";
			ModDrawApi.DrawText(name, plate.X + plate.Width / 2, plate.Y + 4, C(255, 246, 224), DrawStringJustification.DS_ALIGN_CENTER);
			bool focused = sMode != MagicBookMode.Release && string.Equals(def.Id, sSelectedSpellId, StringComparison.OrdinalIgnoreCase);
			if (focused) ModUIPaint.RoundedOutline(r, 8, Cyan, 2);
			else if (hover) ModUIPaint.RoundedOutline(r, 8, Gold, 2);
			if (sMode == MagicBookMode.Select && MagicProfileStore.Current.IsInLoadout(def))
			{
				int bx = r.Right - 18, by = r.Y + 17;
				ModUIPaint.Circle(bx, by, 11, C(40, 110, 66, 250));
				ModUIPaint.Circle(bx, by, 9, Good);
				List<string> lo = MagicProfileStore.Current.BattleLoadout;
				int orderIdx = lo != null ? lo.FindIndex(id => string.Equals(id, def.Id, StringComparison.OrdinalIgnoreCase)) : -1;
				string badge = orderIdx >= 0 ? (orderIdx + 1).ToString() : "✓";
				ModDrawApi.DrawText(badge, bx, by - 8, C(22, 66, 40), DrawStringJustification.DS_ALIGN_CENTER);
			}
		}

		private static void DrawReleaseGrid(int ox, int oy)
		{
			SpellDefinition[] items = GetReleaseItems();
			if (items.Length == 0)
			{
				if (MagicLevelLoadout.HasRule(CurrentBoardRaw))
				{
					ModDrawApi.DrawTextShadow(sFilterMask != 0 ? "当前没有符合筛选条件的可用法术。" : "本关规则未配置任何可用法术。", ox + BookW / 2, oy + 216, ClayInk, DrawStringJustification.DS_ALIGN_CENTER);
					ModDrawApi.DrawTextShadow("本关可用法术由关卡规则指定。", ox + BookW / 2, oy + 244, ClayMuted, DrawStringJustification.DS_ALIGN_CENTER);
				}
				else
				{
					ModDrawApi.DrawTextShadow(sFilterMask != 0 ? "当前没有符合筛选条件的已带入法术。" : "当前没有带入关卡的法术。", ox + BookW / 2, oy + 216, ClayInk, DrawStringJustification.DS_ALIGN_CENTER);
					ModDrawApi.DrawTextShadow("请在选卡界面的模仿者下方点击「法术选择」配置战斗法术。", ox + BookW / 2, oy + 244, ClayMuted, DrawStringJustification.DS_ALIGN_CENTER);
				}
			}
			else DrawSpellGrid(ox, oy, items);
		}

		private static void DrawSplitBrowse(int ox, int oy, ModDrawContext draw, SpellDefinition[] catalog)
		{
			SpellDefinition[] items = SchoolItems(sSelectedSchoolId, catalog);
			if (items.Length == 0) ModDrawApi.DrawTextShadow("这个派系暂时没有法术", ox + 30 + 180, oy + 250, ClayInk, DrawStringJustification.DS_ALIGN_CENTER);
			else DrawSpellGrid(ox, oy, items);
			DrawDetailPane(ox, oy, draw);
		}

		// ================= 右侧图鉴详情（厚边框 + 可滚动文本） =================
		private sealed class DetailLine { public string Text = string.Empty; public SexyColor Color; }
		// 仅保留换行结果。费用、状态、配色与第三方绘制回调仍逐帧计算。
		private static readonly Dictionary<(string text, int width, int measured, int height), string[]> sWrappedDetails = new();
		private static ModUIRect ExpandRect(ModUIRect r, int pad) { return new ModUIRect(r.X - pad, r.Y - pad, r.Width + pad * 2, r.Height + pad * 2); }
		private static void AppendDetailLines(List<DetailLine> lines, string text, int maxWidth, SexyColor color)
		{
			if (string.IsNullOrEmpty(text)) return;
			int measured = ModDrawApi.MeasureTextWidth(text);
			// 无头自检没有字体设备时 MeasureTextWidth 返回 0：用保守估算宽度继续按字符换行，保证逻辑与实机一致可测。
			int width = measured == 0 ? text.Length * 12 : measured;
			if (width <= maxWidth && !text.Contains('\n')) { lines.Add(new DetailLine { Text = text, Color = color }); return; }
			var key = (text, maxWidth, measured, ModDrawApi.MeasureTextHeight());
			if (sWrappedDetails.TryGetValue(key, out var wrapped))
			{
				foreach (string part in wrapped) lines.Add(new DetailLine { Text = part, Color = color });
				return;
			}
			int start = lines.Count;
			string cur = string.Empty;
			for (int i = 0; i < text.Length; i++)
			{
				char ch = text[i];
				if (ch == '\r') continue;
				if (ch == '\n') { if (cur.Length > 0) { lines.Add(new DetailLine { Text = cur, Color = color }); cur = string.Empty; } continue; }
				string trial = cur + ch;
				int trialWidth = ModDrawApi.MeasureTextWidth(trial); if (trialWidth == 0) trialWidth = trial.Length * 12;
				if (cur.Length > 0 && trialWidth > maxWidth)
				{
					lines.Add(new DetailLine { Text = cur, Color = color }); cur = ch.ToString();
				}
				else cur = trial;
			}
			if (cur.Length > 0) lines.Add(new DetailLine { Text = cur, Color = color });
			if (text.Length <= 4096)
			{
				if (sWrappedDetails.Count >= 128) sWrappedDetails.Clear();
				var parts = new string[lines.Count - start];
				for (int i = 0; i < parts.Length; i++) parts[i] = lines[start + i].Text;
				sWrappedDetails[key] = parts;
			}
		}
		private static List<DetailLine> BuildDetailLines(SpellDefinition def, int textWidth)
		{
			List<DetailLine> lines = new List<DetailLine>();
			MagicProfile profile = MagicProfileStore.Current;
			if (!profile.IsUnlocked(def))
			{
				string desc = def.UnlockCondition != null ? def.UnlockCondition.Description : (def.UnlockHint ?? "尚未满足解锁条件");
				AppendDetailLines(lines, (def.IsUsableBy(SpellUsageFlags.Player) ? "解锁条件：" : "解锁方式：") + desc, textWidth, PaperRed);
				lines.Add(new DetailLine { Text = "", Color = PaperInk });
				AppendDetailLines(lines, "当前进度：" + profile.UnlockProgress(def), textWidth, PaperBlue);
				return lines;
			}
			SpellSchool school = SpellSchoolRegistry.Get(def.SchoolId) ?? SpellSchoolRegistry.Get(def.School.ToString());
			string meta = (school != null ? school.Name + "派系" : "法术") + " · " + MagicSpellInput.LifecycleText(def);
			AppendDetailLines(lines, meta, textWidth, PaperMuted);
			AppendDetailLines(lines, "使用归属：" + SpellUsageText.CategoryName(def.Exclusivity) + "（" + SpellUsageText.Describe(def.UsableBy) + "）", textWidth, PaperMuted);
			AppendDetailLines(lines, "释放方式：" + (def.EffectiveActivation == SpellActivationMode.Passive ? "被动触发" : "主动点击释放") + (def.IsZombieBound ? "（僵尸绑定恒为被动）" : ""), textWidth, PaperMuted);
			if (!def.IsUsableBy(SpellUsageFlags.Player)) AppendDetailLines(lines, "非玩家可用：仅可由对应对象使用，不能选入战斗配置。", textWidth, PaperRed);
			lines.Add(new DetailLine { Text = "", Color = PaperInk });
			AppendDetailLines(lines, def.Description ?? string.Empty, textWidth, PaperInk);
			lines.Add(new DetailLine { Text = "", Color = PaperInk });
			AppendDetailLines(lines, "消耗：" + MagicSpellInput.CostShort(def), textWidth, PaperInk);
			if (def.CooldownTicks > 0) AppendDetailLines(lines, "冷却：" + MagicSpellInput.FormatSeconds(def.CooldownTicks) + " 秒", textWidth, PaperInk);
			AppendDetailLines(lines, "目标：" + MagicSpellInput.TargetingText(def.Targeting), textWidth, PaperInk);
			lines.Add(new DetailLine { Text = "", Color = PaperInk });
			bool playerUsable = def.IsUsableBy(SpellUsageFlags.Player);
			string unlockDesc = !playerUsable ? "游戏内遇到并使用后自动解锁" : (def.UnlockCondition != null ? def.UnlockCondition.Description : "初始已解锁");
			AppendDetailLines(lines, (playerUsable ? "解锁条件：" : "解锁方式：") + unlockDesc, textWidth, playerUsable ? PaperGreen : PaperMuted);
			AppendDetailLines(lines, "当前进度：" + profile.UnlockProgress(def), textWidth, PaperBlue);
			if (def.FusionOnly)
				AppendDetailLines(lines, "合成产物：只能通过法术合成获得，不能直接选入。相邻材料进游戏后自动合成并占据材料槽位。", textWidth, PaperBlue);
			if (sMode == MagicBookMode.Select)
			{
				AppendDetailLines(lines, "相邻提示：让可合成的法术在下方槽位顺序条中紧贴在一起，进关卡后自动合成。", textWidth, PaperMuted);
				bool inL = MagicProfileStore.Current.IsInLoadout(def);
				lines.Add(new DetailLine { Text = "", Color = PaperInk });
				AppendDetailLines(lines, inL ? "✓ 已带入本关战斗法术" : "未带入本关 · 点击左侧法术切换", textWidth, inL ? PaperGreen : PaperMuted);
				if (MagicLevelLoadout.HasRule(CurrentBoardRaw)) AppendDetailLines(lines, "注意：当前关卡已由关卡规则强制指定可用法术，规则优先于玩家战斗配置。", textWidth, PaperRed);
			}
			return lines;
		}
		/// <summary>可滚动文本总高度：每行 22 + 底部 8 像素留白，避免最后一行汉字/下划线被裁剪。</summary>
		private static int DetailTotalHeight(int lineCount) { return Math.Max(0, lineCount) * DetailLineH + DetailBottomPad; }
		private static void DrawDetailPane(int ox, int oy, ModDrawContext draw)
		{
			ModUIRect pane = new ModUIRect(ox + RightX, oy + RightY, RightW, RightH);
			// 明显的厚度框：外圈暗木阴影 + 金棕厚边 + 内斜面高光，再嵌入羊皮纸内容。
			ModUIRect outer = ExpandRect(pane, 6);
			ModUIPaint.Shadow(outer, 6, 105);
			ModUIPaint.RoundedRect(outer, 10, C(64, 37, 22, 255));
			ModUIPaint.RoundedOutline(outer, 10, C(214, 166, 96, 255), 3);
			ModUIRect bevel = ExpandRect(pane, 2);
			ModUIPaint.RoundedRect(bevel, 8, C(116, 72, 40, 255));
			ModUIPaint.RoundedOutline(bevel, 8, C(247, 220, 160, 235), 1);
			bool paper = false;
			try { paper = ModDrawApi.DrawAtlasImageStretched(AlmanacPaperImage, pane.X, pane.Y, pane.Width, pane.Height); } catch { paper = false; }
			if (!paper) ModUIPaint.GradientRect(pane, C(243, 229, 194), C(219, 198, 153), false);
			ModUIPaint.RoundedOutline(pane, 6, C(78, 47, 28), 2);
			SpellDefinition def = MagicSpellCatalog.Get(sSelectedSpellId);
			int rx = pane.X, ry = pane.Y, rw = pane.Width;
			if (def == null) { ModDrawApi.DrawText("请选择左侧的法术", rx + rw / 2, ry + 160, PaperMuted, DrawStringJustification.DS_ALIGN_CENTER); return; }
			MagicProfile profile = MagicProfileStore.Current;
			ModDrawApi.SetClipRect(rx + 3, ry + 3, rw - 6, pane.Height - 6);
			try
			{
				bool unlocked = profile.IsUnlocked(def);
				if (!unlocked)
				{
					ModUIRect silhouette = new ModUIRect(rx + 70, ry + 18, rw - 140, 110);
					ModUIPaint.RoundedRect(silhouette, 8, C(116, 100, 88, 170));
					ModUIPaint.RoundedOutline(silhouette, 8, C(92, 76, 64), 2);
					ModUIPaint.Circle(silhouette.X + silhouette.Width / 2, silhouette.Y + 44, 22, C(84, 70, 62, 230));
					ModUIPaint.RoundedRect(new ModUIRect(silhouette.X + silhouette.Width / 2 - 34, silhouette.Y + 70, 68, 24), 6, C(84, 70, 62, 230));
					ModDrawApi.DrawText("?", silhouette.X + silhouette.Width / 2, silhouette.Y + 30, C(196, 178, 156), DrawStringJustification.DS_ALIGN_CENTER, 1.3f);
					ModDrawApi.DrawText("未解锁", rx + rw / 2, ry + 138, PaperRed, DrawStringJustification.DS_ALIGN_CENTER, 1.15f);
				}
				else
				{
					SpellSchool school = SpellSchoolRegistry.Get(def.SchoolId) ?? SpellSchoolRegistry.Get(def.School.ToString());
					SexyColor accent = school != null ? school.Accent : C(174, 142, 255);
					ModUIRect imgFrame = new ModUIRect(rx + 36, ry + 14, rw - 72, 116);
					ModUIPaint.RoundedRect(imgFrame, 7, C(57, 41, 33, 245));
					ModUIRect inner = new ModUIRect(imgFrame.X + 3, imgFrame.Y + 3, imgFrame.Width - 6, imgFrame.Height - 6);
					try { MagicSpellArtResolver.Draw(def, inner, draw, true); } catch (Exception ex) { SpellLogger.Warn("detail art failed: " + ex.Message); }
					ModUIPaint.RoundedOutline(imgFrame, 7, new SexyColor(Math.Min(255, accent.mRed + 30), Math.Min(255, accent.mGreen + 30), Math.Min(255, accent.mBlue + 30), 230), 2);
					ModDrawApi.DrawText(def.Name ?? string.Empty, rx + rw / 2, ry + 136, PaperRed, DrawStringJustification.DS_ALIGN_CENTER, 1.1f);
				}
				int bodyTop = ry + DetailBodyTopOffset, bodyH = DetailBodyHeight;
				int textW = rw - 48;
				List<DetailLine> lines = BuildDetailLines(def, textW);
				int totalH = DetailTotalHeight(lines.Count); int maxScroll = Math.Max(0, totalH - bodyH);
				sDetailScroll = Math.Max(0, Math.Min(maxScroll, sDetailScroll));
				ModDrawApi.SetClipRect(rx + 8, bodyTop, rw - 18, bodyH);
				try
				{
					for (int i = 0; i < lines.Count; i++)
					{
						int ly = bodyTop + i * DetailLineH - sDetailScroll;
						if (ly + DetailLineH < bodyTop || ly >= bodyTop + bodyH) continue;
						if (lines[i].Text.Length == 0) continue;
						ModDrawApi.DrawText(lines[i].Text, rx + 22, ly, lines[i].Color);
					}
				}
				finally { ModDrawApi.ClearClipRect(); }
				if (maxScroll > 0)
				{
					bool active = sDragSlider == 3 || Environment.TickCount < sDetailBarUntil;
					if (active)
					{
						ModUIRect track = new ModUIRect(rx + rw - 13, bodyTop, 7, bodyH);
						DrawAlmanacScrollbar(track, (float)sDetailScroll / maxScroll, (float)bodyH / Math.Max(1, totalH), true);
					}
				}
			}
			finally { ModDrawApi.ClearClipRect(); }
		}

		// ================= 指针 / 滑动 / 点击 =================
		private static bool HitRect(ModUIRect r, int x, int y, int pad)
		{
			return x >= r.X - pad && y >= r.Y - pad && x < r.Right + pad && y < r.Bottom + pad;
		}
		private static void OnBookHoverEnter(ModCustomWidget c, ModUIPointerEvent e) { sHoverX = e.X; sHoverY = e.Y; InvalidateBook(); }
		private static void OnBookHoverLeave(ModCustomWidget c, ModUIPointerEvent e) { sHoverX = -9999; sHoverY = -9999; InvalidateBook(); }
		private static void OnBookPointerDown(ModCustomWidget c, ModUIPointerEvent e)
		{
			if (sBookWidget == null) return;
			sHoverX = e.X; sHoverY = e.Y; sSuppressClick = false; sDragMoved = false;
			int ox = sBookWidget.Rect.X, oy = sBookWidget.Rect.Y;
			if (MaxSchoolScroll() > 0 && HitRect(GetSchoolSliderRect(ox, oy), e.X, e.Y, 8)) { sDragSlider = 1; sSuppressClick = true; UpdateSchoolSlider(e.X); return; }
			if (MaxSpellScroll() > 0 && HitRect(GetSpellScrollTrackRect(ox, oy), e.X, e.Y, 9)) { sDragSlider = 2; sSuppressClick = true; UpdateSpellScroll(e.Y); return; }
			if (sMode != MagicBookMode.Release && HitRect(GetDetailScrollHitRect(ox, oy), e.X, e.Y, 0)) { sDragSlider = 3; sSuppressClick = true; UpdateDetailScroll(e.Y); return; }
			// 拖动内容区域本身也可滑动（触屏/鼠标按住拖动）：按下先记为候选，移动超过 4px 才进入拖动并抑制点击。
			sDragStartX = e.X; sDragStartY = e.Y;
			if (MaxSchoolScroll() > 0 && HitRect(new ModUIRect(ox + 12, oy + SchoolY - 4, BookW - 24, SchoolH + 28), e.X, e.Y, 0)) { sDragSlider = 4; sDragStartScroll = sSchoolScroll; return; }
			int gl = ox + (sMode == MagicBookMode.Release ? 16 : 22), gr = ox + (sMode == MagicBookMode.Release ? BookW - 16 : 436);
			if (e.Y >= oy + ContentTop && e.Y < oy + ContentTop + GridViewportH && e.X >= gl && e.X <= gr)
			{
				if (MaxSpellScroll() > 0) { sDragSlider = 5; sDragStartScroll = sSpellScroll; }
				return;
			}
			if (sMode != MagicBookMode.Release && HitRect(new ModUIRect(ox + RightX - 4, oy + RightY - 4, RightW + 8, RightH + 8), e.X, e.Y, 0))
			{
				if (DetailMaxScroll() > 0) { sDragSlider = 6; sDragStartScroll = sDetailScroll; }
				return;
			}
		}
		private static void OnBookPointerMove(ModCustomWidget c, ModUIPointerEvent e)
		{
			if (sBookWidget == null) return;
			sHoverX = e.X; sHoverY = e.Y;
			long until = Environment.TickCount + BarHoldMs;
			if (sDragSlider == 1) UpdateSchoolSlider(e.X);
			else if (sDragSlider == 2) UpdateSpellScroll(e.Y);
			else if (sDragSlider == 3) UpdateDetailScroll(e.Y);
			else if (sDragSlider == 4)
			{
				int dx = e.X - sDragStartX;
				if (!sDragMoved && Math.Abs(dx) > 4) { sDragMoved = true; sSuppressClick = true; }
				if (sDragMoved) { sSchoolScroll = ClampSchoolScroll(sDragStartScroll - dx); sSchoolBarUntil = until; InvalidateBook(); }
			}
			else if (sDragSlider == 5)
			{
				int dy = e.Y - sDragStartY;
				if (!sDragMoved && Math.Abs(dy) > 4) { sDragMoved = true; sSuppressClick = true; }
				if (sDragMoved) { sSpellScroll = Math.Max(0, Math.Min(MaxSpellScroll(), sDragStartScroll - dy)); sSpellBarUntil = until; InvalidateBook(); }
			}
			else if (sDragSlider == 6)
			{
				int dy = e.Y - sDragStartY;
				if (!sDragMoved && Math.Abs(dy) > 4) { sDragMoved = true; sSuppressClick = true; }
				if (sDragMoved) { sDetailScroll = Math.Max(0, Math.Min(DetailMaxScroll(), sDragStartScroll - dy)); sDetailBarUntil = until; InvalidateBook(); }
			}
			else InvalidateBook();
		}
		private static void OnBookPointerUp(ModCustomWidget c, ModUIPointerEvent e)
		{
			sDragSlider = 0; sDragMoved = false; long until = Environment.TickCount + BarHoldMs;
			sSchoolBarUntil = until; sSpellBarUntil = until; sDetailBarUntil = until;
			InvalidateBook();
		}
		private static ModUIRect GetDetailScrollHitRect(int ox, int oy) { return new ModUIRect(ox + RightX + RightW - 15, oy + RightY + DetailBodyTopOffset, 14, DetailBodyHeight); }
		private static int DetailMaxScroll()
		{
			if (sMode == MagicBookMode.Release) return 0;
			SpellDefinition def = MagicSpellCatalog.Get(sSelectedSpellId); if (def == null) return 0;
			return Math.Max(0, DetailTotalHeight(BuildDetailLines(def, RightW - 48).Count) - DetailBodyHeight);
		}
		private static void UpdateSchoolSlider(int mouseX)
		{
			if (sBookWidget == null) return;
			int max = MaxSchoolScroll(); if (max <= 0) return;
			ModUIRect track = GetSchoolSliderRect(sBookWidget.Rect.X, sBookWidget.Rect.Y);
			int thumbW = SchoolThumbW(track); int usable = Math.Max(1, track.Width - thumbW);
			float progress = Math.Max(0f, Math.Min(1f, (float)(mouseX - track.X - thumbW / 2) / usable));
			sSchoolScroll = (int)Math.Round(progress * max); sSchoolBarUntil = Environment.TickCount + BarHoldMs; InvalidateBook();
		}
		private static void UpdateSpellScroll(int mouseY)
		{
			if (sBookWidget == null) return;
			int ox = sBookWidget.Rect.X, oy = sBookWidget.Rect.Y; int max = MaxSpellScroll(); if (max <= 0) { sSpellScroll = 0; return; }
			int cols, btnW, btnH, gapX, gapY, gridX, top; GetSpellGridMetrics(out cols, out btnW, out btnH, out gapX, out gapY, out gridX, out top);
			int contentH = SpellContentHeight(GetCurrentItems().Length, cols, btnH, gapY);
			ModUIRect track = GetSpellScrollTrackRect(ox, oy);
			int thumbH = Math.Max(28, Math.Min(track.Height, (int)((long)track.Height * GridViewportH / Math.Max(1, contentH))));
			int travel = Math.Max(1, track.Height - thumbH);
			float progress = Math.Max(0f, Math.Min(1f, (float)(mouseY - track.Y - thumbH / 2) / travel));
			sSpellScroll = (int)Math.Round(progress * max); sSpellBarUntil = Environment.TickCount + BarHoldMs; InvalidateBook();
		}
		private static void UpdateDetailScroll(int mouseY)
		{
			if (sBookWidget == null || sMode == MagicBookMode.Release) return;
			SpellDefinition def = MagicSpellCatalog.Get(sSelectedSpellId); if (def == null) return;
			int total = DetailTotalHeight(BuildDetailLines(def, RightW - 48).Count); int max = Math.Max(0, total - DetailBodyHeight); if (max <= 0) { sDetailScroll = 0; return; }
			int ox = sBookWidget.Rect.X, oy = sBookWidget.Rect.Y; int trackY = oy + RightY + DetailBodyTopOffset;
			int thumbH = Math.Max(28, Math.Min(DetailBodyHeight, (int)((long)DetailBodyHeight * DetailBodyHeight / Math.Max(1, total))));
			int travel = Math.Max(1, DetailBodyHeight - thumbH);
			float progress = Math.Max(0f, Math.Min(1f, (float)(mouseY - trackY - thumbH / 2) / travel));
			sDetailScroll = (int)Math.Round(progress * max); sDetailBarUntil = Environment.TickCount + BarHoldMs;
			InvalidateBook();
		}
		private static void OnBookWheel(ModCustomWidget c, ModUIPointerEvent e)
		{
			if (sBookWidget == null) return;
			int ox = sBookWidget.Rect.X, oy = sBookWidget.Rect.Y;
			ModUIRect svp = GetSchoolViewport(ox, oy);
			long until = Environment.TickCount + BarHoldMs;
			if (HitRect(new ModUIRect(ox + 12, oy + SchoolY - 4, BookW - 24, SchoolH + 20), e.X, e.Y, 0))
			{
				sSchoolScroll = ClampSchoolScroll(sSchoolScroll - Math.Sign(e.DeltaY) * 52); sSchoolBarUntil = until; InvalidateBook(); e.Handled = true; return;
			}
			if (sMode != MagicBookMode.Release && HitRect(new ModUIRect(ox + RightX - 6, oy + RightY - 6, RightW + 12, RightH + 12), e.X, e.Y, 0))
			{
				SpellDefinition def = MagicSpellCatalog.Get(sSelectedSpellId);
				int total = def != null ? DetailTotalHeight(BuildDetailLines(def, RightW - 48).Count) : 0;
				int max = Math.Max(0, total - DetailBodyHeight);
				sDetailScroll = Math.Max(0, Math.Min(max, sDetailScroll - Math.Sign(e.DeltaY) * 52));
				sDetailBarUntil = until; InvalidateBook(); e.Handled = true; return;
			}
			int gridLeft = ox + (sMode == MagicBookMode.Release ? 16 : 22), gridRight = ox + (sMode == MagicBookMode.Release ? BookW - 16 : 436);
			if (e.Y >= oy + ContentTop && e.Y <= oy + ContentTop + GridViewportH && e.X >= gridLeft && e.X <= gridRight)
			{
				sSpellScroll = Math.Max(0, Math.Min(MaxSpellScroll(), sSpellScroll - Math.Sign(e.DeltaY) * 56));
				sSpellBarUntil = until; InvalidateBook(); e.Handled = true;
			}
		}
		private static void OnBookClick(ModCustomWidget c, ModUIPointerEvent e)
		{
			if (sBookWidget == null) return;
			sHoverX = e.X; sHoverY = e.Y;
			if (sSuppressClick) { sSuppressClick = false; return; }
			int ox = sBookWidget.Rect.X, oy = sBookWidget.Rect.Y;
			TabLayout tabs = GetTabLayout(ox, oy);
			if (HitRect(tabs.Close, e.X, e.Y, 2)) { CloseBook(); return; }
			if (tabs.ShowBrowse && HitRect(tabs.Browse, e.X, e.Y, 0)) { SetMode(MagicBookMode.Browse); return; }
			if (tabs.ShowRelease && HitRect(tabs.Release, e.X, e.Y, 0)) { SetMode(MagicBookMode.Release); return; }
			// 左下角「专属」「排序」弹出列表入口（不占据屏幕、不遮挡法术网格）。
			if (HitRect(GetFilterButtonRect(ox, oy), e.X, e.Y, 2)) { OpenExclusivePopup(ox, oy); return; }
			if (HitRect(GetSortButtonRect(ox, oy), e.X, e.Y, 2)) { OpenSortPopup(ox, oy); return; }
			// 选卡页底部「已选槽位顺序条」：点击已占用的槽位取消该位置法术（调整顺序请自行取消后按目标顺序重新点选）。
			if (sMode == MagicBookMode.Select)
			{
				for (int i = 0; i < MagicProfileStore.MaxBattleSpells; i++)
				{
					if (!HitRect(GetLoadoutSlotRect(ox, oy, i), e.X, e.Y, 0)) continue;
					List<string> lo = MagicProfileStore.Current.BattleLoadout;
					if (lo != null && i < lo.Count)
					{
						string removedId = lo[i];
						lo.RemoveAt(i);
						MagicProfileStore.Save();
						SpellDefinition rd = MagicSpellCatalog.Get(removedId);
						Notify("已移出槽位 " + (i + 1) + (rd != null ? "：" + rd.Name : string.Empty));
						InvalidateBook();
					}
					return;
				}
			}
			// 派系卡槽（仅浏览/选择模式；释放模式统一一页）
			ModUIRect vp = GetSchoolViewport(ox, oy);
			if (sMode != MagicBookMode.Release && HitRect(vp, e.X, e.Y, 0))
			{
				int local = e.X - (ox + SchoolX) + sSchoolScroll;
				if (local >= 0)
				{
					int idx = local / (SchoolBtnW + SchoolGap), within = local % (SchoolBtnW + SchoolGap);
					SpellSchool[] schools = GetVisibleSchools();
					if (within < SchoolBtnW && idx >= 0 && idx < schools.Length)
					{
						if (!string.Equals(sSelectedSchoolId, schools[idx].Id, StringComparison.OrdinalIgnoreCase))
						{
							sSelectedSchoolId = schools[idx].Id; sSpellScroll = 0; sDetailScroll = 0; sSpellBarUntil = 0; sDetailBarUntil = 0; sSelectedSpellId = string.Empty;
							EnsureSelection();
						}
						InvalidateBook(); return;
					}
				}
			}
			SpellDefinition[] items = GetCurrentItems();
			// 法术按钮网格
			int cols, btnW, btnH, gapX, gapY, gridX, top; GetSpellGridMetrics(out cols, out btnW, out btnH, out gapX, out gapY, out gridX, out top);
			int gx = e.X - (ox + gridX), gy = e.Y - (oy + top) + sSpellScroll;
			if (gx >= 0 && e.Y >= oy + top && e.Y < oy + top + GridViewportH)
			{
				int col = gx / (btnW + gapX), row = gy / (btnH + gapY);
				int lx = gx % (btnW + gapX), ly = gy % (btnH + gapY);
				if (col >= 0 && col < cols && row >= 0 && lx < btnW && ly < btnH)
				{
					int idx = row * cols + col;
					if (idx >= 0 && idx < items.Length)
					{
						SpellDefinition def = items[idx];
						if (sMode == MagicBookMode.Release)
						{
							// 释放模式：先校验解锁/装备/冷却/代价；无法支付时绝不进入选点过程。全局无目标法术释放后直接关闭法术书回到游戏。
							object ruleBoard = CurrentBoardRaw;
							MagicProfile rp = MagicProfileStore.Current;
							if (!rp.IsUnlocked(def) && !MagicLevelLoadout.IsUnlockedFor(ruleBoard, def)) Notify("尚未解锁：" + rp.UnlockProgress(def));
							else if (!MagicLevelLoadout.IsAvailable(ruleBoard, def)) Notify("本关未带入该法术");
							else if (def.Targeting == SpellTargetingMode.None)
							{
								bool cast = MagicSpellInput.CastForRelease(def.Id);
								if (cast) { CloseBookInternal(); return; }
								Notify(string.IsNullOrEmpty(MagicSpellInput.LastError) ? "释放失败" : MagicSpellInput.LastError);
							}
							else
							{
								SpellBoard rb = new SpellBoard(ModDebugApi.CurrentBoard ?? TestBoardOverride);
								string pre = MagicSpellInput.PrecheckRelease(def, rb);
								if (!string.IsNullOrEmpty(pre)) Notify(pre);
								else { BeginTargeting(def); return; }
							}
							InvalidateBook(); return;
						}
						if (!string.Equals(sSelectedSpellId, def.Id, StringComparison.OrdinalIgnoreCase)) { sSelectedSpellId = def.Id; sDetailScroll = 0; sDetailBarUntil = 0; }
						MagicProfile profile = MagicProfileStore.Current;
						if (!profile.IsUnlocked(def)) Notify("尚未解锁：" + profile.UnlockProgress(def));
						else if (sMode == MagicBookMode.Select)
						{
							string reason; if (MagicProfileStore.TryToggleLoadout(def, out reason))
								Notify(profile.IsInLoadout(def) ? "已带入关卡：" + def.Name : "已移出本关：" + def.Name);
							else Notify(reason);
						}
						InvalidateBook(); return;
					}
				}
			}
		}

		// ================= 释放模式手动选点 / 选目标 =================
		private sealed class TargetPreview
		{
			public bool Valid;
			public bool HasSnap;
			public SpellAimPoint Aim;
			public SpellTarget Snapped;
			public ModUIWorldPoint Hit;
			public List<SpellTarget> Affected = new List<SpellTarget>();
			public string BlockReason = string.Empty;
			public SpellReleaseContext Release;
			public SpellReleaseMode Mode;
		}
		private static bool TryCellAt(SpellBoard board, int x, int y, out int row, out int col)
		{
			row = -1; col = -1; if (!board.IsValid) return false;
			try
			{
				// 以坡度感知的格子实际矩形（与选择框 GetCellBounds 一致）拾取，屋顶/自定义坡度地图上不会选偏。
				if (board.TryPickCell(x, y, out row, out col) && row >= 0 && row < board.Rows && col >= 0 && col < board.Columns) return true;
				row = -1; col = -1;
				return false;
			}
			catch { return false; }
		}
		private static bool TryNearestTarget(SpellBoard board, int sx, int sy, bool zombiesOnly, int radius, out SpellTarget best)
		{
			best = default(SpellTarget);
			float bestD = ModNativeWorldApi.DesignToScreenLength(board.BoardObject, radius);
			List<SpellTarget> all = new List<SpellTarget>();
			all.AddRange(board.GetZombies());
			if (!zombiesOnly)
			{
				all.AddRange(board.GetPlants()); all.AddRange(board.GetGridItems()); all.AddRange(board.GetCoins()); all.AddRange(board.GetProjectiles());
			}
			for (int i = 0; i < all.Count; i++)
			{
				SpellTarget t = all[i]; if (!t.IsValid) continue;
				// 以视觉包围盒到指针的最近距离吸附（图像内为 0），而不是对象锚点坐标。
				float d = t.VisualBounds.DistanceTo(sx, sy);
				if (d <= bestD) { bestD = d; best = t; }
			}
			return best.IsValid;
		}
		private static TargetPreview ComputeTargetPreview(SpellDefinition def, SpellBoard board, int sx, int sy)
		{
			TargetPreview pv = new TargetPreview(); if (def == null || board == null || !board.IsValid) return pv;
			SpellReleaseContext rc = SpellReleaseRules.Evaluate(def, board, sx, sy); pv.Release = rc; pv.Mode = SpellReleaseRules.EffectiveMode(def);
			if (rc == null || !rc.HasCandidate) { pv.Valid = false; pv.BlockReason = rc != null ? rc.RejectReason : "请选择有效的释放目标"; return pv; }
			if (pv.Mode == SpellReleaseMode.Object)
			{
				SpellTarget snapped = rc.Target; if (!snapped.IsValid) return pv;
				int tr = snapped.Row, tc = snapped.Col;
				// 吸附落点取目标视觉中心（按图像边界），与选择圈绘制/命中判定保持一致。
				int vcx = (int)Math.Round(snapped.VisualCenterX), vcy = (int)Math.Round(snapped.VisualCenterY);
				if (snapped.Kind == SpellEntityKind.Zombie) tc = ModNativeWorldApi.PixelToGridX(board.BoardObject, vcx, vcy);
				if (tr < 0 || tr >= board.Rows) tr = 0; if (tc < 0 || tc >= board.Columns) tc = 0;
				pv.Aim = new SpellAimPoint { Valid = true, Row = tr, Col = tc, X = vcx, Y = vcy };
				pv.HasSnap = true; pv.Snapped = snapped;
			}
			else if (pv.Mode == SpellReleaseMode.Cell)
			{
				if (!rc.HasCell) return pv;
				int bx, by, bw, bh;
				if (ModNativeWorldApi.GetCellBounds(board.BoardObject, rc.CellRow, rc.CellCol, out bx, out by, out bw, out bh)) pv.Aim = new SpellAimPoint { Valid = true, Row = rc.CellRow, Col = rc.CellCol, X = bx + bw / 2, Y = by + bh / 2 };
				else pv.Aim = new SpellAimPoint { Valid = true, Row = rc.CellRow, Col = rc.CellCol, X = board.GridToPixelX(rc.CellCol, rc.CellRow) + (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(board.BoardObject, 40f)), Y = board.GridToPixelY(rc.CellCol, rc.CellRow) + (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(board.BoardObject, 44f)) };
			}
			else
			{
				if (!rc.InField) return pv;
				int row = rc.CellRow, col = rc.CellCol;
				if (!rc.HasCell)
				{
					if (!board.TryPickCell(sx, sy, out row, out col))
					{
						col = ModNativeWorldApi.PixelToGridX(board.BoardObject, sx, sy); row = ModNativeWorldApi.PixelToGridY(board.BoardObject, sx, sy);
					}
					if (row < 0) row = sy < board.GridToPixelY(0, 0) ? 0 : board.Rows - 1; if (col < 0) col = sx < board.GridToPixelX(0, 0) ? 0 : board.Columns - 1;
					row = Math.Max(0, Math.Min(board.Rows - 1, row)); col = Math.Max(0, Math.Min(board.Columns - 1, col));
				}
				pv.Aim = new SpellAimPoint { Valid = true, Row = row, Col = col, X = sx, Y = sy };
			}
			pv.Valid = true;
			pv.Hit = new ModUIWorldPoint { X = sx, Y = sy, Row = pv.Aim.Row, Col = pv.Aim.Col, Valid = true, Board = board.BoardObject };
			try
			{
				if (def.Query != null)
				{
					SpellCast probe = new SpellCast { Aim = pv.Aim, Definition = def, BoardObject = board.BoardObject };
					pv.Affected = def.Query.Resolve(board, probe).Where(t => t.IsValid).ToList();
				}
				else if (pv.HasSnap && (def.Targeting == SpellTargetingMode.Entity || def.Targeting == SpellTargetingMode.PointAndEntity))
					pv.Affected = new List<SpellTarget> { pv.Snapped };
			}
			catch { }
			if (!string.IsNullOrEmpty(rc.RejectReason)) { pv.BlockReason = rc.RejectReason; return pv; }
			try
			{
				SpellCaster caster = MagicSpellInput.PickPlayerCaster(board, def, pv.Aim);
				pv.BlockReason = MagicSpellInput.BlockReason(def, board, pv.Aim, caster, true);
			}
			catch (Exception ex) { pv.BlockReason = ex.Message; }
			return pv;
		}
		/// <summary>法术范围的设计像素半径（与 spells.json 的 query.withinRadiusOf.r / zone.radius 一致）；绘制时统一换算为逻辑虚拟屏半径。</summary>
		private static int PreviewRadius(SpellDefinition def) { return SpellPreviewPainter.DefaultDesignRadius(def); }
		private static bool BeginTargeting(SpellDefinition def)
		{
			if (def == null) return false;
			SpellBoard board = new SpellBoard(ModDebugApi.CurrentBoard ?? TestBoardOverride); if (!board.IsValid) { Notify("当前不在对局中"); return false; }
			string pre = MagicSpellInput.PrecheckRelease(def, board);
			if (!string.IsNullOrEmpty(pre)) { Notify(pre); return false; }
			sTargeting = true; sTargetSpellId = def.Id;
			int px = SafeScreenWidth / 2, py = SafeScreenHeight / 2;
			try { ModUIApi.TryGetPointerPosition(out px, out py); } catch { }
			sTargetHoverX = px; sTargetHoverY = py;
			CloseBookInternal();
			try { if (sTargetOverlay != null) sTargetOverlay.Invalidate(); } catch { }
			return true;
		}
		private static void OnTargetClick(int x, int y)
		{
			if (!sTargeting) return;
			int screenW = SafeScreenWidth;
			if (HitRect(GetTargetCancelRect(screenW), x, y, 0)) { CancelTargeting(); return; }
			SpellDefinition def = MagicSpellCatalog.Get(sTargetSpellId); if (def == null) { CancelTargeting(); return; }
			SpellBoard board = new SpellBoard(ModDebugApi.CurrentBoard ?? TestBoardOverride);
			if (!board.IsValid) { Notify("当前不在对局中"); CancelTargeting(); return; }
			TargetPreview pv = ComputeTargetPreview(def, board, x, y);
			if (!pv.Valid) { Notify(string.IsNullOrEmpty(pv.BlockReason) ? "请选择有效的释放位置或目标" : pv.BlockReason); return; }
			if (!string.IsNullOrEmpty(pv.BlockReason)) { Notify(pv.BlockReason); return; }
			bool ok = MagicSpellInput.CastAtHit(def.Id, pv.Hit, true);
			if (ok) CancelTargeting();
			else { try { if (sTargetOverlay != null) sTargetOverlay.Invalidate(); } catch { } }
		}
		private static ModUIRect GetTargetCancelRect(int screenWidth) { return new ModUIRect(Math.Max(0, screenWidth - 132), 18, 116, 44); }
		private static void DrawTargetOverlay(ModCustomWidget w, ModDrawContext d)
		{
			if (!sTargeting || w == null) return;
			SpellDefinition def = MagicSpellCatalog.Get(sTargetSpellId); if (def == null) return;
			SpellBoard board = new SpellBoard(ModDebugApi.CurrentBoard ?? TestBoardOverride); if (!board.IsValid) return;
			int sw = SafeScreenWidth, sh = SafeScreenHeight;
			ModUIPaint.RoundedRect(new ModUIRect(w.Rect.X, w.Rect.Y, w.Rect.Width, w.Rect.Height), 0, new SexyColor(12, 8, 22, 30));
			// Android/触摸友好：显式大号取消按钮，不依赖右键或键盘。
			ModUIRect cancelRect = GetTargetCancelRect(sw);
			ModUIPaint.Shadow(cancelRect, 5, 90);
			ModUIPaint.RoundedRect(cancelRect, 9, new SexyColor(92, 36, 34, 244));
			ModUIPaint.RoundedOutline(cancelRect, 9, C(255, 206, 142), 2);
			ModDrawApi.DrawText("✕ 取消选择", cancelRect.X + cancelRect.Width / 2, cancelRect.Y + 12, C(255, 242, 214), DrawStringJustification.DS_ALIGN_CENTER);
			TargetPreview pv = ComputeTargetPreview(def, board, sTargetHoverX, sTargetHoverY);
			SpellSchool school = SpellSchoolRegistry.Get(def.SchoolId); SexyColor accent = school != null ? school.Accent : C(190, 160, 255);
			SexyColor danger = C(255, 116, 104);
			SexyColor hi = !string.IsNullOrEmpty(pv.BlockReason) ? danger : new SexyColor(Math.Min(255, accent.mRed + 50), Math.Min(255, accent.mGreen + 50), Math.Min(255, accent.mBlue + 50), 250);
			bool customHandled = false;
			if (pv.Release != null)
			{
				SpellReleaseRenderContext rrc = new SpellReleaseRenderContext { Definition = def, Spell = def.CodeSpell, Release = pv.Release, Draw = d, Accent = accent, Danger = danger, ScreenWidth = sw, ScreenHeight = sh };
				if (def.CodeSpell != null) { try { customHandled = def.CodeSpell.RenderRelease(rrc); } catch (Exception ex) { SpellLogger.Warn("Spell.RenderRelease failed: " + ex.Message); customHandled = false; } }
				else if (def.ReleaseRule != null && def.ReleaseRule.Renderer != null) { try { customHandled = def.ReleaseRule.Renderer(rrc); } catch (Exception ex2) { SpellLogger.Warn("release renderer failed: " + ex2.Message); customHandled = false; } }
				if (!customHandled && pv.Valid)
				{
					// 默认释放选择渲染：对象=对象吸附圈；格子=与 GetCellBounds 完全一致的整格框（无 +2/+6 偏移/缩放）；任意位置=指针准星+范围圈，不吸附格子。
					if (pv.Mode == SpellReleaseMode.Object && pv.Release.HasTarget)
					{
						SpellTarget target = pv.Release.Target;
						ModVisualBounds vb = target.VisualBounds;
						int tx = (int)Math.Round(target.VisualCenterX), ty = (int)Math.Round(target.VisualCenterY);
						// 选择圈/十字刻度以对象图像（视觉边界）为基准：圆心=图像中心，半径=max(30, 外接圆半径)。
						rrc.DrawTargetRing(hi, 30, 2);
						int halfW = Math.Max(30, (int)Math.Ceiling(vb.IsValid ? vb.Width * 0.5f : 30f));
						int halfH = Math.Max(30, (int)Math.Ceiling(vb.IsValid ? vb.Height * 0.5f : 30f));
						ModDrawApi.DrawLine(tx - halfW - 10, ty, tx - halfW - 2, ty, 2, hi); ModDrawApi.DrawLine(tx + halfW + 2, ty, tx + halfW + 10, ty, 2, hi);
						ModDrawApi.DrawLine(tx, ty - halfH - 10, tx, ty - halfH - 2, 2, hi); ModDrawApi.DrawLine(tx, ty + halfH + 2, tx, ty + halfH + 10, 2, hi);
					}
					else if (pv.Mode == SpellReleaseMode.Cell && pv.Release.HasCell)
					{
						rrc.DrawCellFrame(hi, 2, true);
						// 内侧细描边仅作层次高光，外框本身仍精确铺满整个格子。
						ModUIRect cellRect;
						if (SpellReleaseRenderContext.TryGetCellRect(pv.Release, out cellRect))
							ModUIPaint.RoundedOutline(new ModUIRect(cellRect.X + 2, cellRect.Y + 2, cellRect.Width - 4, cellRect.Height - 4), 2, new SexyColor(255, 255, 255, 64), 1);
					}
					else if (pv.Mode == SpellReleaseMode.Anywhere)
					{
						// 范围圈：支持 spells.json preview.range 样式与 Spell.RenderPreviewRange / Preview.RangeRenderer 自定义绘制。
						int radius = SpellPreviewPainter.ResolveRangeRadius(def, board.BoardObject);
						if (radius > 0)
						{
							SpellPreviewPainter.TryDrawRange(new SpellPreviewRenderContext
							{
								Definition = def, Release = rrc, Draw = d, IsRange = true,
								CenterX = sTargetHoverX, CenterY = sTargetHoverY, Radius = radius, Accent = accent,
								Style = def.Preview != null ? def.Preview.Range : null
							});
						}
						rrc.DrawCrosshair(hi, 14, 2);
					}
					for (int i = 0; i < pv.Affected.Count; i++)
					{
						SpellTarget t = pv.Affected[i]; if (!t.IsValid) continue;
						if (pv.HasSnap && pv.Snapped.IsValid && t.Kind == pv.Snapped.Kind && Math.Abs(t.X - pv.Snapped.X) < 1f && Math.Abs(t.Y - pv.Snapped.Y) < 1f) continue;
						// 受影响对象提示圈：按图像视觉边界，支持 preview.affected 样式与自定义绘制器。
						int rr = SpellPreviewPainter.ResolveAffectedRadius(def, t);
						if (rr <= 0) continue;
						SpellPreviewPainter.TryDrawAffected(new SpellPreviewRenderContext
						{
							Definition = def, Release = rrc, Draw = d, IsRange = false,
							CenterX = (int)Math.Round(t.VisualCenterX), CenterY = (int)Math.Round(t.VisualCenterY),
							Radius = rr, Accent = accent, Target = t,
							Style = def.Preview != null ? def.Preview.Affected : null
						});
					}
				}
			}
			int by = sh - 66, bx = Math.Max(10, sw / 2 - 250), bw = Math.Min(sw - 20, 500);
			string prompt = pv.Mode == SpellReleaseMode.Object ? "请指向有效对象" : (pv.Mode == SpellReleaseMode.Cell ? "请选择棋盘内的格子" : "请选择场地内的位置");
			string action = pv.Mode == SpellReleaseMode.Object ? "点击此对象并释放" : (pv.Mode == SpellReleaseMode.Cell ? "点击此格子并释放" : "点击此处并释放");
			string title = def.Name + " · " + (pv.Valid ? action : prompt);
			string sub = !string.IsNullOrEmpty(pv.BlockReason) ? (pv.Valid ? "当前无法释放：" : string.Empty) + pv.BlockReason : "点击释放 · 点右上角「取消选择」返回";
			ModUIPaint.Shadow(new ModUIRect(bx, by, bw, 52), 5, 80);
			ModUIPaint.RoundedRect(new ModUIRect(bx, by, bw, 52), 8, new SexyColor(24, 17, 28, 235));
			ModUIPaint.RoundedOutline(new ModUIRect(bx, by, bw, 52), 8, hi, 2);
			ModDrawApi.DrawText(title, sw / 2, by + 6, C(255, 244, 216), DrawStringJustification.DS_ALIGN_CENTER, 0.95f);
			ModDrawApi.DrawText(sub, sw / 2, by + 27, string.IsNullOrEmpty(pv.BlockReason) ? ClayMuted : Warn, DrawStringJustification.DS_ALIGN_CENTER, 0.86f);
		}
	}
}
