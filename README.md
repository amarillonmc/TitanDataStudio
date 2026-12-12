# Titan Data Studio

Mu76573 / MAIN 1.04D 的独立 Windows x86 数据编辑器。左侧选择数据表，中间按名称、绝对编号或 `组/组内号` 查找记录，右侧直接对照客户端与服务端的值。

## 启动

在当前工作区运行 `bin\Release\TitanDataStudio.exe`。搬到其他机器时，把同目录的 EXE、`TitanModelCodec.dll` 和 `TitanDataStudio.ini` 一起复制，并安装 .NET Framework 4.8。仓库的 `release\TitanDataStudio-win32.zip` 提供相同程序、模型 DLL、许可证和配置。首次使用可点「数据目录」指定位置，也可用 `TitanDataStudio.exe --config "D:\MU\studio.ini"` 打开另一份配置。

```ini
ClientRoot=D:\MU\Client
ServerRoot=D:\MU\Server
Language=Chn
UILanguage=zh-CN
CodePage.Chn=936
CodePage.Eng=1252
CodePage.Por=1252
CodePage.Spn=1252
CodePage.Server=936
```

窗口右上角的「界面语言 / Interface language」可立即切换简体中文和 English，选择保存在当前 INI 的 `UILanguage` 中（`zh-CN` 或 `en-US`）。工具栏的「数据语言 / Data language」单独选择正在编辑的客户端文件。界面切换会保留当前记录、筛选条件和待保存的修改。

客户端根目录包含 `Data\Local`。服务端根目录包含 `GameServer\SCF_Connect.ini` 与 `Data`。相对路径以当前 INI 所在目录为基准。随构建提供的配置指向工作区内 `TTBuild\runtime` 的运行包，验证脚本另用临时副本。服务端的套装文本实际使用 CP936，例如方案 1 为「战士的」。

## 地图编辑器

在顶部点「地图编辑器…」进入 2D 和 3D 工作区。用「风铃屿示例」直接查看程序生成的岛屿，或点「新建」从空白地形、灰度高度图、外部 S6 场景或当前图开始。首选从 1.04D 实包配置好客户端与服务端目录，以便分配地图号、门号和菜单号。详见[地图制作与命令行指南](docs/MapEditor.md)。

![风铃屿的三维编辑界面](docs/windbell.png)

![风铃屿的二维编辑界面](docs/windbell-plan.png)

编译会将示例复制到程序旁的 `Examples`。示例工程与[生成脚本](Examples/Windbell.mjs)一并打包。重新编译后运行 `.\Tests\VerifyMaps.ps1`、`.\Tests\VerifyUI.ps1`。在已有两版 GameServer 离线测试宿主时，`.\Tests\VerifyMapServer.ps1` 用临时配置验证示例的门与 M 菜单。

## 编辑和同步

- **编辑一个字段。** 在右侧编辑客户端或服务端的值。两端都支持的数值会随改动联动，两边已有的其他差异继续保留。「包含文本」决定是否同时修改另一端的名称及指令。灰格表示当前一侧没有该字段。
- **把已有数据传到另一端。** 选「选中记录」或「当前全表」，再选方向。目标中已有的记录按字段更新，缺少的记录在容量允许时建立。目标无法表示的值会在同步结果中列出，操作者可以先修正该行再同步。
- **同步语言。** 选择源语言和范围，点击「同步数值到其他语言」。已有译文留在原语言。需要创建新行且文件格式要求非空标题时，编辑器用 `#编号` 占位。切到目标语言即可翻译该条。纯文案表直接在对应语言中编辑。
- **传送菜单。** 不同语言的同一编号可能是不同地图。编辑器按 Gate 匹配目的地，遇到有歧义的对应关系会提示。向客户端执行全表同步时，还会按服务端的 MoveNumber 调整可确定的编号，使目标语言的地图名随目的地一起移动。样本中 #40 的客户端 Gate 347 与服务端 Gate 334 存在分歧。可选中该编号，使用单条双向同步按钮核对两侧地图名，确认要采用的 Gate。
- **保存。** 「保存全部」或 Ctrl+S 提交所有表和语言的待写入内容。切换记录、语言和数据表期间保留编辑。保存前检查磁盘版本并编码校验所有目标。每次实际写入会保存原件到 `%LOCALAPPDATA%\TitanDataStudio\History`。保存出错时回滚已替换的文件，启动时也会检查中断的批次。
- **资源导入。** 模型与图片窗口有独立的导入和另存按钮，确认后直接写入所选资源。替换模型或纹理时，原件以 `.bak` 后缀留在相邻目录。

### 新增一件物品

1. 在「物品属性」选相同类别的模板，点「新增」。输入目标编号，例如 `0/256`。复制模板可以继承装备位置、格数、数值和职业要求。勾选「同时建立物品提示模板」会一并建立普通提示记录。
2. 填写客户端与服务端名称及属性。点「提示模板」修改悬浮标题、行顺序、文案编号、颜色和样式。双击行文案的字段名可打开对应字典条目；双击等级模板引用可打开相应变体。
3. 用「Tooltip 预览」调整强化等级、人物属性、耐久、数量和幸运，查看当前工作中的数值和文案。预览会标明无法依据当前实例求值的行。套装归属、分档与全套属性可在预览下方核对。
4. 点「物品模型」预览现有模型或打开外部 BMD。检查贴图、动作、视角、强化与发光，再确认导入清单。新编号需要落在 MAIN 或随包 DLL 已注册的模型槽位。拥有模型文件与表记录的物品，其实际战斗或使用效果仍由服务端实现。
5. 分别为物品属性与提示模板执行跨语言数值同步，按需补译标题和字典，最后保存全部。

### 新增或编辑套装

1. 打开「套装方案」。点「新增」会建议一个可用编号（1–63），避开客户端各语言和服务端已有的方案，以及物品已引用的编号。可以复制选中方案的属性，再为新套装挑选部件。编辑已有套装时，点「选择部件…」打开全套清单，也可以点某个部件的缩略图直接定位到它。
2. 在左侧按模型缩略图挑选物品，也可按类别、双端物品名、绝对编号或 `组/组内号` 查找。选中物品可以放大预览客户端模型，并查看两端的 A、B 槽分别属于哪个套装。双击左侧物品即可加入，双击右侧成员即可移除。「撤销此件更改」可单独还原该件物品。
3. 新部件会占用双端同一个空槽。已有另一套归属时，该套装及其合成等级保留。仅在一端有归属的部件也会出现在清单里，选中后可点「补齐双端归属」。两端没有共同空槽时，界面会显示原因。
4. 核对客户端与服务端的套装名称，点「应用」将方案和部件加入当前编辑。可继续在属性表调整分档和全套加成，最后点「保存全部」一起写回双端。「取消」会放弃本次弹窗内的更改。客户端各语言共用部件归属，套装名称可按语言分别翻译。

![「战士的」套装部件选择器，选中 8/5 皮铠并显示模型](docs/set-parts.png)

## 表与格式

| 功能 | 客户端来源 | 服务端来源 |
| --- | --- | --- |
| 物品属性 | 语言目录 Item，8192 × 84 | Data01，当前为 Item(New).txt |
| 套装归属、套装方案 | 根目录 ItemSetType；语言目录 ItemSetOption，64 个方案槽 | Data37、Data36 |
| 物品附加效果 | 根目录 ItemAddOption，8192 × 16 | Data34、Data35，当前共用 Data\Misc\ItemAddOption.txt |
| 移动、技能、旧任务 | 语言目录 MoveReq、Skill、Quest | Data05、Data02、Data03 |
| 物品与技能提示 | ItemTooltip、ItemLevelTooltip、ItemTooltipText、MasterSkillTooltip | 客户端语言资源 |
| 文本、任务对白、NPC | Text、QuestWords、Dialog、NpcName | 客户端语言资源 |
| 镶嵌、和谐与精炼译名 | SocketItem、JewelOfHarmonyOption、JewelOfHarmonySmelt 的名称，以及 PentagramJewelOptionValue 的元素说明 | 客户端翻译 |
| 状态、帮助、滚动提示 | BuffEffect、HelpData、Slide | 客户端语言资源 |

数据表格式对照的 MAIN 的 SHA-256 为 `1255975415B50F0FB082C7094AF128E210825A191DD85A93BE0BC923B0A09FBE`。工程依据该版加载行为、四套实包和本工作区 GameServer 加载器。物品提示按记录里的 ID 建索引，新模板追加到有效记录末尾。带校验的文件按各自的种子与校验范围重算。服务端写入保留注释、分段、换行与未编辑字段。四条特殊技能的服务端计数超过客户端字节宽度，以独立字段呈现。

格式核对参考 `../1.04D-客户端物品显示.md` 与 `PriorClientServer/serverz.7z → Exceed.7z → Exceed/Fusion`。Fusion 用于对照文件布局。以实际数据复核了其中的版本差异，例如大师技能提示最后还有独立的点数说明和四个前提文本槽。

## 模型与图片

资源窗口浏览 Data\Item、Player、NPC、Monster 下的 BMD，支持此运行包的模型版本 0x0A、0x0C 和 0x0E。它使用网格、UV、贴图和骨骼帧绘制，可拖动旋转、滚轮缩放并播放动作。缺失贴图会在预览中列出。物品模型窗口可预览自选发光颜色，并将该编号的 RGB 写入 Data\glow.gld。发光强度依据所选强化等级做近似着色。对于尚未核实的注册，界面会标出推测路径，导入时需手选目标。游戏 DLL 的专用粒子效果仍需进游戏验收。

图片工具支持 OZJ ↔ JPEG、OZT ↔ TGA、OZB ↔ BMP，并支持 PNG 与跨格式另存。同一对格式的封装与解封保留图像载荷；重新编码为 JPEG 会有压缩损失。TGA 支持 24/32 位真彩和 RLE。

### 将 MMD 模型转为 MU 资源

先将模型包解压，保留 PMX 与贴图之间的相对路径。在「模型与图片…」中点「转换 MMD…」，选择 PMX 2.0 或 2.1 模型、用途、输出目录、英文文件基名和尺寸。可以先导出到空目录，再用模型窗口核对脚底位置、材质与动作。

| 用途 | 转换结果 | 游戏中使用的位置 |
| --- | --- | --- |
| NPC / 怪物 | 一个角色 BMD 和贴图，可独立预览待机姿势 | 导入客户端 NPC 或 Monster 的注册路径。固定 NPC 还需要服务端编号与出生点 |
| 五件装备 | 头盔、铠甲、护腿、手套、靴子五个 BMD，按当前客户端的参考装备分配面片与骨骼 | Data/Player。须为人物选择合适的已注册装备槽位，穿戴后检查关节和接缝 |
| 单件物品 | 一个刚性 BMD 和贴图，尺寸可调 | Data/Item 中对应的物品模型槽位 |

例如，转换 Mogg 的《兽娘动物园》沙猫 v2.00，可在解压目录运行以下命令。输出的 BMD 引用同目录的 MU 贴图。若文件基名或尺寸不同，可在最后两个参数调整。

```powershell
& 'D:\Github\ProjectTT\TitanDataStudio\bin\Release\TitanDataStudio.exe' --convert-mmd npc '.\Sunaneko.pmx' '.\MU' SandCat 140 | Out-Host
```

转换使用 PMX 的网格、基础 UV、骨骼和漫反射材质。角色的多骨骼权重需要简化为 MU 的单骨骼绑定。包内的 VMD 动作、表情变形、物理模拟和 MME 着色器不参与转换。沙猫原包的眉毛叠加特效属于 MME，转换后的外观以导出的基础贴图为准。

本工作区的 Mu76573 已将沙猫登记为 **NPC 210**，出生点在**勇者大陆（128，124）**。模型为 `Data/NPC/SandCat.bmd`，身高 140 MU 单位。NPC 的前两个动作槽使用生成的呼吸待机，其余动作槽保持站姿。Studio 的「NPC 名称」表中可按 210 查找四套语言的名称。

重新制作本地运行包时，将沙猫模型及七张贴图放入客户端的 `Data/NPC` 后，运行工作区现有的 `TTBuild/client104d/install.py` 安装器来登记模型和名称。服务端模板的 `data/Monsters/Monster.txt` 与 `MonsterSetBase.txt` 分别含有 210 的属性和出生点。

## 构建和验证

在含 MSBuild 及 .NET Framework 4.8 targeting pack 的 Visual Studio Build Tools 环境下运行。常规构建使用随仓库提供的 x86 模型解码 DLL，其重建步骤和 Crypto++ 许可在 `AssetsNative`。

```powershell
.\Build.ps1 -Package
.\Tests\Verify.ps1
.\Tests\VerifyAssets.ps1 -AllModels
.\Tests\VerifyAssets.ps1 -MmdCharacter 'D:\Models\Sunaneko.pmx'
.\Tests\VerifyUI.ps1
```

数据回归读取四语言实包，复制需要写入的文件后验证往返、编辑、双向同步、物品与提示联动新增、传送编号、编码与越界保护，以及文件占用后的回滚。资源回归涵盖网格、动作、发光、贴图转换与导入冲突；可用 `-KeepPreviews` 保留临时生成的 PNG。WinForms 回归从真实入口选择配置、切换语言、保存正在编辑的格子，并打开 Tooltip 与模型预览。验证脚本支持指定样本位置。
