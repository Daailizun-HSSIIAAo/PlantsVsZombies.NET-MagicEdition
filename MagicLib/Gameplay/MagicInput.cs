using System;
using System.Collections.Generic;
using System.Linq;
using Lawn.Modding;
using MagicEdition.Spells;

namespace MagicEdition.Gameplay
{
	/// <summary>玩家/脚本施法输入：卡组/解锁校验、消耗说明、施法者与落点解析，最终统一走 SpellSystem.Cast。</summary>
	public static class MagicSpellInput
	{
		public static string LastError = string.Empty;

		public static List<SpellCost> Flatten(SpellCost cost)
		{
			List<SpellCost> list = new List<SpellCost>();
			if (cost == null) return list;
			if (cost is DiscountedCost) { list.AddRange(Flatten(((DiscountedCost)cost).Inner)); return list; }
			if (cost is CompositeCost) { foreach (SpellCost p in ((CompositeCost)cost).Parts) list.AddRange(Flatten(p)); return list; }
			list.Add(cost); return list;
		}

		private static string CostText(int fallback, string formula)
		{
			if (string.IsNullOrWhiteSpace(formula)) return fallback.ToString();
			// 图鉴没有施法上下文。只求常量表达式，绝不为渲染消耗随机数。
			if (!SpellFormula.TryEvaluate(formula, new SpellFormulaContext { ConstantsOnly = true }, out float amount)) return "动态";
			return ((int)Math.Clamp(Math.Floor(amount + 0.0001f), 0d, int.MaxValue)).ToString();
		}

		public static string CostShort(SpellDefinition def)
		{
			List<SpellCost> parts = Flatten(def != null ? def.Cost : null);
			if (parts.Count == 0) return "免费";
			List<string> s = new List<string>();
			foreach (SpellCost c in parts)
			{
				if (c is SunCost sc) s.Add("阳" + CostText(sc.Amount, sc.Formula));
				else if (c is EnergyCost ec) { ModResourceDefinition rd = ResourceRegistry.Get(ec.ResourceId); s.Add((rd != null && rd.Id.EndsWith(":mana") ? "魔" : (rd != null ? rd.Name : ec.ResourceId)) + CostText(ec.Amount, ec.Formula)); }
				else if (c is HealthCost hc) s.Add(hc.Flat > 0 ? "命" + hc.Flat : "命" + (int)Math.Round(hc.Percent * 100) + "%");
				else if (c is ChargeCost cc) s.Add("充" + cc.Amount);
				else if (c is CooldownCost cdc) s.Add("冷" + cdc.Ticks);
			}
			return string.Join("+", s);
		}

		public static string CostLong(SpellDefinition def)
		{
			if (def == null) return string.Empty;
			List<SpellCost> parts = Flatten(def.Cost);
			if (parts.Count == 0) return "无（免费）";
			List<string> s = new List<string>();
			foreach (SpellCost c in parts)
			{
				if (c is SunCost sc) s.Add("阳光 " + CostText(sc.Amount, sc.Formula));
				else if (c is EnergyCost ec) { ModResourceDefinition rd = ResourceRegistry.Get(ec.ResourceId); s.Add((rd != null ? rd.Name : ec.ResourceId) + " " + CostText(ec.Amount, ec.Formula)); }
				else if (c is HealthCost hc) s.Add(hc.Flat > 0 ? "生命 " + hc.Flat : "生命 " + (int)Math.Round(hc.Percent * 100) + "%");
				else if (c is ChargeCost cc) s.Add("充能 " + cc.Amount);
				else if (c is CooldownCost cdc) s.Add("冷却 " + cdc.Ticks + " tick");
			}
			return string.Join(" + ", s);
		}

		public static string LifecycleText(SpellDefinition def)
		{
			SpellLifecycle lc = def.Lifecycle ?? new SpellLifecycle();
			switch (lc.Mode)
			{
				case SpellLifecycleMode.CastTime: return "吟唱 " + (def.CastTimeTicks > 0 ? def.CastTimeTicks : lc.DelayedTicks) + "t（可打断/退款）";
				case SpellLifecycleMode.Channelled: return "引导 " + lc.DurationTicks + "t / 间隔 " + lc.TickIntervalTicks + "t";
				case SpellLifecycleMode.Duration: return "持续 " + lc.DurationTicks + "t / 周期 " + lc.TickIntervalTicks + "t";
				case SpellLifecycleMode.Permanent: return "永久（局内）";
				case SpellLifecycleMode.Triggered: return "触发式（休眠 → OnFire）";
				case SpellLifecycleMode.Delayed: return "延迟 " + lc.DelayedTicks + "t 后生效";
				case SpellLifecycleMode.Repeating: return "周期 " + lc.TickIntervalTicks + "t" + (lc.Repeats > 0 ? " ×" + lc.Repeats : "") + (lc.DurationTicks > 0 ? " / 持续 " + lc.DurationTicks + "t" : "");
				case SpellLifecycleMode.Charged: return "充能型（满 " + (lc.MaxCharges > 0 ? lc.MaxCharges : 3) + " 层自动释放）";
				case SpellLifecycleMode.Projectile: return "弹体飞行（可拦截）";
				default: return "瞬发";
			}
		}

		public static string TargetingText(SpellTargetingMode t)
		{
			switch (t) { case SpellTargetingMode.None: return "全局/无对象"; case SpellTargetingMode.Point: return "纯位置"; case SpellTargetingMode.PointAndEntity: return "位置+实体范围"; default: return "实体目标"; }
		}

		public static string CastStateText(SpellDefinition def, SpellBoard board)
		{
			if (def == null || board == null) return string.Empty;
			int cd = SpellSystem.GetCooldownRemainingFor(board.BoardObject, def);
			if (cd > 0) return "冷却中 " + FormatSeconds(cd) + "s";
			if (def.ChargeBankMax > 0)
			{
				int cur = SpellSystem.GetAvailableCharges(board.BoardObject, def), max = SpellSystem.GetMaxCharges(board.BoardObject, def.Id);
				if (max <= 0) max = def.ChargeBankMax;
				if (cur <= 0) return "充能耗尽";
				return "充能 " + cur + "/" + max;
			}
			return "就绪";
		}
		public static string FormatSeconds(int ticks) { return (ticks / 100.0).ToString("0.0"); }

		public static SpellCaster PickPlayerCaster(SpellBoard board, SpellDefinition def, SpellAimPoint aim)
		{
			if (board == null) return new NullCaster();
			if (def == null || def.Targeting == SpellTargetingMode.None) return new NullCaster();
			SpellTarget[] plants = board.GetPlants();
			if (plants.Length == 0) return new NullCaster();
			SpellTarget best = default(SpellTarget); int bestScore = int.MaxValue;
			for (int i = 0; i < plants.Length; i++)
			{
				SpellTarget p = plants[i];
				if (!p.IsValid) continue;
				int score = 0;
				if (aim.Valid)
				{
					score = Math.Abs(p.Row - aim.Row) * 1000 + Math.Abs(p.Col - aim.Col);
				}
				else score = i;
				if (score < bestScore) { bestScore = score; best = p; }
			}
			return best.IsValid ? new EntityCaster { Target = best, ExplicitFaction = SpellFaction.Plant } : new NullCaster();
		}

		public static string BlockReason(SpellDefinition def, SpellBoard board, SpellAimPoint aim, SpellCaster caster, bool requireEquipped)
		{
			if (def == null) return "未知法术";
			if (board == null || !board.IsValid) return "当前不在对局中";
			if (def.HiddenFromBook) return "该法术不可直接施放";
			if (!def.IsUsableBy(SpellUsageFlags.Player)) return "该法术仅供" + SpellUsageText.Describe(def.UsableBy) + "使用";
			if (!MagicProfileStore.Current.IsUnlocked(def) && !MagicLevelLoadout.IsUnlockedFor(board.BoardObject, def)) return "尚未解锁（" + MagicProfileStore.Current.UnlockProgress(def) + "）";
			if (requireEquipped && !MagicLevelLoadout.IsAvailable(board.BoardObject, def)) return "本关未带入该法术";
			if (SpellSystem.GetCooldownRemainingFor(board.BoardObject, def) > 0) return "冷却中";
			if ((def.Targeting == SpellTargetingMode.Point || def.Targeting == SpellTargetingMode.PointAndEntity) && (!aim.Valid || !board.InBounds(aim.Row, aim.Col))) return "需要选择有效的棋盘落点";
			if (def.ChargeBankMax > 0 && SpellSystem.GetAvailableCharges(board.BoardObject, def) <= 0) return "充能耗尽";
			return CostBlockReason(def, board, caster);
		}

		/// <summary>费用可支付性预检（含公式化阳光/资源费用，非破坏性）：无法支付则返回原因，不改变棋盘资源。</summary>
		public static string CostBlockReason(SpellDefinition def, SpellBoard board, SpellCaster caster)
		{
			if (def == null || board == null || !board.IsValid) return "当前不在对局中";
			List<SpellCost> parts = Flatten(def.Cost);
			if (parts.Count == 0) return string.Empty;
			SpellCast probe = new SpellCast { Definition = def, BoardObject = board.BoardObject };
			if (caster != null) probe.Casters.Add(caster);
			long sunCost = 0;
			long healthCost = 0;
			var energy = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
			foreach (SpellCost c in parts)
			{
				// 随机费用在真实施法建立后才抽取，预检不使用虚拟的种子拒绝玩家。
				if (c is SunCost sc && !CostMath.Randomized(sc.Formula)) sunCost += sc.ResolveAmount(probe);
				else if (c is EnergyCost ec)
				{
					if (CostMath.Randomized(ec.Formula)) continue;
					string id = ResourceRegistry.Get(ec.ResourceId)?.Id ?? ec.ResourceId ?? string.Empty;
					energy.TryGetValue(id, out long total);
					long need = energy[id] = total + ec.ResolveAmount(probe);
					if (need > int.MaxValue || !ResourceRegistry.CanAfford(board.BoardObject, ec.ResourceId, (int)need))
					{
						ModResourceDefinition rd = ResourceRegistry.Get(ec.ResourceId);
						return "资源不足：" + (rd != null ? rd.Name : ec.ResourceId) + "（需要 " + need + "，当前 " + ResourceRegistry.Get(board.BoardObject, ec.ResourceId) + "）";
					}
				}
				else if (c is CooldownCost cd && !cd.CanAfford(board.BoardObject, probe)) return "冷却中";
				else if (c is ChargeCost cc) { if (SpellSystem.GetAvailableCharges(board.BoardObject, def) < cc.Amount) return "充能不足"; }
				else if (c is HealthCost hc)
				{
					SpellTarget ct = default(SpellTarget);
					if (caster != null) foreach (SpellTarget t in caster.Entities) if (t.IsValid && t.CanDamage) { ct = t; break; }
					if (!ct.IsValid) return "血魔法需要一个存活的释放者（植物）";
					int cost = hc.Flat > 0 ? hc.Flat : (int)Math.Ceiling(ct.MaxHealth * hc.Percent);
					healthCost += cost;
					if (ct.Health <= healthCost) return "生命不足，无法支付血魔法";
				}
			}
			if (sunCost > 0 && board.Sun < sunCost) return "阳光不足（需要 " + sunCost + "，当前 " + board.Sun + "）";
			return string.Empty;
		}

		/// <summary>进入手动选择释放位置前的完整预检：解锁/装备/冷却/充能/费用（包括血魔法释放者），失败则不得进入选点。</summary>
		public static string PrecheckRelease(SpellDefinition def, SpellBoard board)
		{
			if (def == null) return "未知法术";
			if (board == null || !board.IsValid) return "当前不在对局中";
			if (def.HiddenFromBook) return "该法术不可直接施放";
			if (!def.IsUsableBy(SpellUsageFlags.Player)) return "该法术仅供" + SpellUsageText.Describe(def.UsableBy) + "使用";
			MagicProfile profile = MagicProfileStore.Current;
			if (!profile.IsUnlocked(def) && !MagicLevelLoadout.IsUnlockedFor(board.BoardObject, def)) return "尚未解锁（" + profile.UnlockProgress(def) + "）";
			if (!MagicLevelLoadout.IsAvailable(board.BoardObject, def)) return "本关未带入该法术";
			int cd = SpellSystem.GetCooldownRemainingFor(board.BoardObject, def);
			if (cd > 0) return "冷却中（还需 " + FormatSeconds(cd) + " 秒）";
			if (def.ChargeBankMax > 0 && SpellSystem.GetAvailableCharges(board.BoardObject, def) <= 0) return "充能耗尽";
			if (def.Targeting != SpellTargetingMode.None && Flatten(def.Cost).Any(c => c is HealthCost))
			{
				string reason = "血魔法需要一个存活的释放者（植物）";
				foreach (var plant in board.GetPlants())
				{
					if (!plant.IsValid || !plant.CanDamage) continue;
					reason = CostBlockReason(def, board, new EntityCaster { Target = plant, ExplicitFaction = SpellFaction.Plant });
					if (string.IsNullOrEmpty(reason)) return string.Empty;
				}
				return reason;
			}
			return CostBlockReason(def, board, null);
		}

		public static bool CastAtHit(string defId, ModUIWorldPoint hit, bool fromHud)
		{
			SpellDefinition def = MagicSpellCatalog.Get(defId);
			if (def == null) { Report("未知法术"); return false; }
			SpellBoard board = new SpellBoard(ModDebugApi.CurrentBoard ?? MagicUI.TestBoardOverride);
			if (!board.IsValid) { Report("当前不在对局中"); return false; }
			SpellAimPoint aim = def.Targeting == SpellTargetingMode.None ? default(SpellAimPoint) : SpellAimPoint.FromHit(hit);
			SpellTargetSelector selector = null;
			if (def.Targeting != SpellTargetingMode.None)
			{
				int px = hit != null ? hit.X : 0, py = hit != null ? hit.Y : 0;
				if (px == 0 && py == 0 && hit != null && hit.Row >= 0 && hit.Col >= 0)
				{
					int bx, by, bw, bh; if (ModNativeWorldApi.GetCellBounds(board.BoardObject, hit.Row, hit.Col, out bx, out by, out bw, out bh)) { px = bx + bw / 2; py = by + bh / 2; }
				}
				SpellReleaseContext rc = SpellReleaseRules.Evaluate(def, board, px, py);
				if (!rc.Allowed) { Report(string.IsNullOrEmpty(rc.RejectReason) ? "该位置不满足释放条件" : rc.RejectReason); return false; }
				SpellReleaseMode mode = SpellReleaseRules.EffectiveMode(def);
				if (mode == SpellReleaseMode.Object && rc.HasTarget)
				{
					SpellTarget t = rc.Target; int tr = t.Row, tc = t.Col;
					if (!t.IsValid) { Report("目标已失效"); return false; }
					if (def.Query == null && (def.Targeting == SpellTargetingMode.Entity || def.Targeting == SpellTargetingMode.PointAndEntity))
						selector = new SingleTargetSelector(t);
					// 落点取目标视觉中心（按图像边界），而非对象锚点坐标。
					int vcx = (int)Math.Round(t.VisualCenterX), vcy = (int)Math.Round(t.VisualCenterY);
					if (t.Kind == SpellEntityKind.Zombie) tc = ModNativeWorldApi.PixelToGridX(board.BoardObject, vcx, vcy);
					if (tr < 0 || tr >= board.Rows) tr = 0; if (tc < 0 || tc >= board.Columns) tc = 0;
					aim = new SpellAimPoint { Valid = true, Row = tr, Col = tc, X = vcx, Y = vcy };
				}
				else if (mode == SpellReleaseMode.Cell && rc.HasCell)
				{
					int bx, by, bw, bh;
					if (ModNativeWorldApi.GetCellBounds(board.BoardObject, rc.CellRow, rc.CellCol, out bx, out by, out bw, out bh)) aim = new SpellAimPoint { Valid = true, Row = rc.CellRow, Col = rc.CellCol, X = bx + bw / 2, Y = by + bh / 2 };
					else aim = new SpellAimPoint { Valid = true, Row = rc.CellRow, Col = rc.CellCol, X = board.GridToPixelX(rc.CellCol, rc.CellRow) + (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(board.BoardObject, 40f)), Y = board.GridToPixelY(rc.CellCol, rc.CellRow) + (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(board.BoardObject, 44f)) };
				}
				else if (mode == SpellReleaseMode.Anywhere)
				{
					int row = rc.CellRow, col = rc.CellCol;
					if (!rc.HasCell)
					{
						if (!board.TryPickCell(px, py, out row, out col))
						{
							row = ModNativeWorldApi.PixelToGridY(board.BoardObject, px, py); col = ModNativeWorldApi.PixelToGridX(board.BoardObject, px, py);
						}
						row = Math.Max(0, Math.Min(board.Rows - 1, row < 0 ? 0 : row)); col = Math.Max(0, Math.Min(board.Columns - 1, col < 0 ? 0 : col));
					}
					aim = new SpellAimPoint { Valid = true, Row = row, Col = col, X = px, Y = py };
				}
			}
			if (def.Targeting != SpellTargetingMode.None && (!aim.Valid || aim.Row < 0 || aim.Col < 0 || aim.Row >= board.Rows || aim.Col >= board.Columns)) { Report("落点不在棋盘内"); return false; }
			return CastWithAim(def, board, aim, fromHud, selector);
		}

		/// <summary>释放模式：点击法术按钮后自动选一个合理的落点/目标并直接施放（无需打开图鉴或确认）。</summary>
		public static bool CastForRelease(string defId)
		{
			SpellDefinition def = MagicSpellCatalog.Get(defId);
			if (def == null) { Report("未知法术"); return false; }
			SpellBoard board = new SpellBoard(ModDebugApi.CurrentBoard ?? MagicUI.TestBoardOverride);
			if (!board.IsValid) { Report("当前不在对局中"); return false; }
			SpellAimPoint aim = ChooseAutoAim(def, board);
			return CastWithAim(def, board, aim, true);
		}

		private static SpellAimPoint CellAim(SpellBoard board, int row, int col)
		{
			row = Math.Max(0, Math.Min(board.Rows - 1, row)); col = Math.Max(0, Math.Min(board.Columns - 1, col));
			int bx, by, bw, bh;
			if (ModNativeWorldApi.GetCellBounds(board.BoardObject, row, col, out bx, out by, out bw, out bh)) return new SpellAimPoint { Valid = true, Row = row, Col = col, X = bx + bw / 2, Y = by + bh / 2 };
			return new SpellAimPoint { Valid = true, Row = row, Col = col, X = board.GridToPixelX(col, row) + (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(board.BoardObject, 40f)), Y = board.GridToPixelY(col, row) + (int)Math.Round(ModNativeWorldApi.DesignToScreenLength(board.BoardObject, 44f)) };
		}
		private static SpellAimPoint TargetAim(SpellBoard board, SpellTarget t)
		{
			int col = t.Col, row = t.Row;
			// 落点取目标视觉中心（按图像边界），与选择圈/命中判定同一基准。
			int cx = (int)Math.Round(t.VisualCenterX), cy = (int)Math.Round(t.VisualCenterY);
			if (t.Kind == SpellEntityKind.Zombie) { col = ModNativeWorldApi.PixelToGridX(board.BoardObject, cx, cy); row = t.Row; }
			if (row < 0 || col < 0) { row = Math.Max(0, Math.Min(board.Rows - 1, t.Row < 0 ? 0 : t.Row)); col = Math.Max(0, Math.Min(board.Columns - 1, col < 0 ? 0 : col)); }
			return new SpellAimPoint { Valid = true, Row = row, Col = col, X = cx, Y = cy };
		}

		/// <summary>为释放模式推导默认释放位置：按僵尸（最靠左/最密集者）、格位物品、金币、子弹等候选逐个用真实 Query 评分，选命中最多且最靠前的落点。</summary>
		public static SpellAimPoint ChooseAutoAim(SpellDefinition def, SpellBoard board)
		{
			if (def == null || !board.IsValid) return default(SpellAimPoint);
			if (def.Targeting == SpellTargetingMode.None) return default(SpellAimPoint);
			string id = def.Id ?? string.Empty;
			// 血祭：以自身植物位置为落点（实际目标由 Self 选择器取释放者）。
			if (id.EndsWith(":blood_sacrifice", StringComparison.OrdinalIgnoreCase))
			{
				SpellTarget p = board.GetPlants().OrderBy(t => t.X).FirstOrDefault();
				return p.IsValid ? TargetAim(board, p) : CellAim(board, 1, 0);
			}
			List<SpellAimPoint> candidates = new List<SpellAimPoint>();
			AddCandidates(candidates, board.GetCoins().OrderBy(t => t.X).ToArray(), board);
			AddCandidates(candidates, board.GetGridItems().OrderBy(t => t.Row).ThenBy(t => t.Col).ToArray(), board);
			AddCandidates(candidates, board.GetProjectiles().OrderBy(t => t.X).ToArray(), board);
			AddCandidates(candidates, board.GetZombies().Where(t => t.IsValid && t.Zombie.IsAlive).OrderBy(t => t.X).ToArray(), board);
			if (candidates.Count == 0)
			{
				int r = Math.Min(board.Rows - 1, 2), c = Math.Min(board.Columns - 1, 4);
				return CellAim(board, r, c);
			}
			if (def.Targeting == SpellTargetingMode.Point || def.Query == null)
			{
				// 血/自身等 Entity 无 Query：优先植物自身（SelfSelector 默认），否则任意合法落点。
				if (def.Targeting == SpellTargetingMode.Entity)
				{
					SpellTarget p = board.GetPlants().OrderBy(t => t.X).FirstOrDefault();
					if (p.IsValid) return TargetAim(board, p);
				}
				// 纯位置法术优先选最靠左僵尸的位置；若其位于该格则仍可作为落点（区域/放置法术只依赖格位）。
				SpellTarget firstZ = board.GetZombies().Where(t => t.IsValid && t.Zombie.IsAlive).OrderBy(t => t.X).FirstOrDefault();
				if (firstZ.IsValid) return TargetAim(board, firstZ);
				return candidates[0];
			}
			SpellAimPoint best = default(SpellAimPoint); int bestScore = -1;
			for (int i = 0; i < candidates.Count; i++)
			{
				SpellAimPoint cand = candidates[i];
				try
				{
					SpellCast probe = new SpellCast { Aim = cand, Definition = def, BoardObject = board.BoardObject };
					int hits = def.Query.Resolve(board, probe).Count(t => t.IsValid);
					if (hits > bestScore) { bestScore = hits; best = cand; }
				}
				catch { }
			}
			return best;
		}
		private static void AddCandidates(List<SpellAimPoint> list, SpellTarget[] targets, SpellBoard board)
		{
			for (int i = 0; i < targets.Length; i++)
			{
				if (!targets[i].IsValid) continue;
				SpellAimPoint a = TargetAim(board, targets[i]);
				if (list.All(x => Math.Abs(x.X - a.X) > 1f || Math.Abs(x.Y - a.Y) > 1f || x.Row != a.Row || x.Col != a.Col)) list.Add(a);
			}
		}

		public static bool CastImmediate(string defId, SpellAimPoint aim, bool requireEquipped)
		{
			SpellDefinition def = MagicSpellCatalog.Get(defId);
			if (def == null) { Report("未知法术"); return false; }
			SpellBoard board = new SpellBoard(ModDebugApi.CurrentBoard);
			return CastWithAim(def, board, aim, requireEquipped);
		}

		private static bool CastWithAim(SpellDefinition def, SpellBoard board, SpellAimPoint aim, bool requireEquipped, SpellTargetSelector selector = null)
		{
			SpellCaster caster = PickPlayerCaster(board, def, aim);
			string reason = BlockReason(def, board, aim, caster, requireEquipped);
			if (!string.IsNullOrEmpty(reason)) { Report(reason); return false; }
			bool ok = SpellSystem.Cast(board.BoardObject, def, caster, aim, selector);
			if (!ok)
			{
				string msg = "施法未生效（可能无目标、消耗不足或处于冷却）";
				Report(msg);
			}
			return ok;
		}

		private static void Report(string msg)
		{
			LastError = msg ?? string.Empty;
			MagicUI.Notify(msg ?? string.Empty);
		}
	}
}
