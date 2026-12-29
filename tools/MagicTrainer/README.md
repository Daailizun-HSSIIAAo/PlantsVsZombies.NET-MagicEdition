# MagicTrainer 魔法版外置调试器

仅在本地调试使用。游戏内没有调试界面、按钮或热键；全部界面在独立 WinForms 进程 `MagicTrainer.exe`。

## 启动

1. 使用已部署 `Mods\magic_trainer_bridge` 的 GL 或 DX 游戏（本地两个运行目录已部署）。
2. 运行 `D:\MagicEdition\MagicTrainer\dist\MagicTrainer.exe`（或构建输出 `tools\MagicTrainer\bin\Release\MagicTrainer.exe`）。
3. 先启动游戏到主菜单或关卡，再点调试器左上角 **连接 / 重连游戏**。
4. 进入关卡后开启“自动刷新(450ms)”即可监视。

## 监视

- 植物：句柄、类型、行/列、坐标、当前/最大血量、存活、魅惑、睡眠、状态、绑定法术。
- 僵尸：原版类型或 MOD 精英原型、行/坐标、本体及上限、速度、原版防具、MOD 护甲、冰冻/黄油/冰封、啃食、魅惑、状态、绑定及持有法术。
- 子弹：类型、行列坐标、XYZ 速度、运动类型、年龄、伤害标志、是否倒戈植物弹。
- 金币/阳光：原版及 MOD 自定义金币，位置、速度、面值、年龄。
- 格子物品：原版墓碑/梯子/坑洞/传送门等及 MOD 自定义格位物品，行列坐标、耐久/计数器、状态、年龄。
- 全部法术绑定：绑定 Id、法术 Id/名称、触发方式、间隔、归属。
- 右上属性面板显示所选对象全部快照字段；黄色底色字段可编辑，点“应用修改”。

## 操作

- **放置**：选择类别与类型，填行列或 X/Y 设计像素坐标。
  - 植物：调用原版 AddPlant；MOD 植物按注册表名称/numeric Id。
  - 僵尸：原版类型（不随机精英化）或 MOD 原型/精英（如旗帜/铁桶精英）。
  - 子弹：原版及 MOD 弹种，可设初始 VX/VY/VZ；默认正常阵营，可勾选 hostileVisual 仅通过协议调试。
  - 金币/阳光与格子物品：原版及 MOD 注册内容；原版格子物品当前放置支持墓碑、梯子、坑洞。
- **游戏鼠标位置**：游戏保持前台，鼠标放在游戏内按全局热键 **F8**；调试器不会抢焦点，会把当前格行列和设计坐标填入“放置”区。游戏在前台时调试器顶部还实时预览当前鼠标格/坐标。鼠标物理客户区坐标会按 `GetClientRect` 与游戏实际逻辑视口 `mWidth×mHeight`（通常 800×480）等比换算后再映射格位/设计像素，支持窗口拉伸与高 DPI。
- **法术绑定**：
  - 先在监视页选中植物/僵尸/其他实体。
  - 选择法术（可按名称/Id检索）和周期，点“绑定到选中对象”。
  - 僵尸走 `ZombieSpellRollModule.AttachSpellsToZombie`，保留各内容注册的附件语义；植物及其他目标走 `SpellBindings.BindInterval`。
  - “解除该对象全部法术”会清除僵尸槽位并注销该对象的所有 SpellBindings。
- **Board**：设置阳光、金币、逻辑倍速、禁止暂停、清除全部僵尸。
- **对象移除**：调用各实体原版 Die/Remove 路径。

## 架构

- `MagicTrainer.exe`：WinForms，外置独立进程；全局 F8 用 RegisterHotKey，读取光标用 GetCursorPos + ScreenToClient。
- `MagicTrainerBridge.dll`：极轻量调试 MOD，仅命名管道服务 + `Board.UpdateGameObjects` Postfix，将请求封送到游戏主线程后读写对象，不注册任何玩法内容、不改游戏绘制、不提供游戏内 UI。
- 管道：`MagicTrainerBridge_{游戏PID}`，`NamedPipeServerStream` + `PipeOptions.CurrentUserOnly`，JSON 一行请求一行响应。
- 界面响应：外置程序所有管道请求均异步串行，自动刷新与鼠标预览不会阻塞 WinForms 消息循环；游戏主线程暂停时最多只等待当前异步请求超时，界面仍可拖动、切换页签和点击重连。桥接对已超时的排队操作做取消标记，恢复后不会补执行旧操作。

### 协议操作

`ping`、`catalog`、`snapshot`、`point`、`place`、`bind`、`unbind`、`modify`、`remove`、`board`。

## 限制

- 仅在游戏主循环推进时处理请求；主菜单/暂停长期不更新时返回“游戏主线程未响应”。
- 原版格位物品的任意类型完整生成只提供墓碑/梯子/坑洞；其余原生类型可监视/修改属性但未强行构造复杂初始化状态。
- 自定义金币仅监视/修改，标准原版金币及 MOD 金币均可通过放置区生成。
- 修改未列入白名单的内部字段不生效；高级技能状态请通过绑定法术触发。
