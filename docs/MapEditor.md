# Titan Data Studio 地图编辑器

适用本工作区的 Mu76573 / 1.04D 客户端和支持 CustomWorlds 的普通服、城战服。运行 `TitanDataStudio.exe`，在「数据目录」中选客户端根目录和服务端根目录，再点「地图编辑器…」。界面跟随主窗口的中英文设置。3D 使用 Windows OpenGL，2D 可以单独工作。

## 先试一张原创地图

点「风铃屿示例」，在中央灯塔旁按住右键旋转，滚轮缩放，中键平移。单击右侧小地图可以跳到岛的另一边。切换「2D」查看路网、传送门和刷点。

示例含 7 种原创 BMD、854 个物件实例、5 条门记录和 5 个刷点。地形、地表、光照、贴图和模型由随包的 `Examples/Windbell.mjs` 生成。仓库 NPC 和群怪沿用服务端已登记的角色编号。示例用当前工作区的 83 号地图和 468–472 号门，点击示例本身不会注册地图。第一次保存会让你另选工程路径。

## 从零开始

1. **新建**会建议空闲编号。填中英文名称，选择空白草地、泥地或 256 × 256 灰度图。空白图带 14 种程序化基础地表，中心安全区内有一个重生点，不需要从原版地图复制模型。也可以选外部 `WorldN`，将配套的 `ObjectN` 放在旁边。
2. **绘制地形**时使用抬高、降低、平整和平滑。铺地会替换底层，混合会在它上面涂第二层。Alt + 单击采样地表、光照或高度。按住 Shift 拖框一次处理矩形。地形、材质与碰撞可以分开编辑。
3. **导入资源**时先选「铺地」或「放置物件」。右侧可导入新资源或替换选中项。地面图片可用 PNG、JPEG、BMP、TGA 或 MU 封装格式。BMD 的贴图放在模型旁，可用配套封装图或同名 PNG。目标客户端的贴图尺寸上限按 1024 × 1024 检查。模型导入自动处理贴图同名冲突并将 v14 转为 v12。
4. **放置物件**时单击地面，Shift 拖框可按种子、密度、最小间距、旋转与缩放范围批量散布。间距按物件中心计算。大模型相交时仍需手动调整。选择工具下拖动可移动物件，双击改 XYZ、旋转和缩放，Shift 拖框可整体变换、复制、贴地或删除。物件单位为每格 100 MU，旋转使用度。Ctrl + 单击可穿过门和刷点标记选择模型。
5. **设置通行**时用绿色标安全区、红色标阻挡 4、紫色标阻挡 8。「通行」只清除上述三个标志。选中模型后可按底部顶点估算矩形碰撞，确认后写入阻挡 4，门洞和桥面需要人工修正。
6. **布置角色和门**时单击放 NPC，拖框画群怪区。刷怪矩形含终点，最大终点为 254，导出时自动转换为服务端的开区间上界。先画「落点」，再画「传送门」并选择目标。列表会核对当前图和已登记地图，支持直接输入门号。重生区与 M 菜单共用落点。移动重生区时，原来指向区内的传送 Bot 也会跟随调整。新图不会自动添加 Bot。
7. **地图设置**可修改名称、等级、费用和音乐。中英文名称分别按 CP936 和 ASCII 检查，每项最多 31 字节。音乐可填客户端 Music 目录中的文件名，或选本地 MP3、OGG 随工程带走。文件名使用 ASCII，留空静音。
8. **检查与导出**会核对资源、双端占用、到达路径、重生点、门、NPC 和群怪区。可先保存未完成的工程，修复错误后再导出。「图层 PNG」菜单也可以导出地表预览、生成 512 × 512 的 `mini_map.OZT`。小地图是生成时的地表快照，不会自动重画或生成专用的 Minimap.bmd 标记。

### 常用操作

| 操作 | 快捷方式 |
| --- | --- |
| 缩放、平移、3D 旋转 | 滚轮、中键、右键 |
| 切回选择、编辑选中项 | Esc、Enter |
| 复制、删除 | Ctrl+D、Delete |
| 撤销、重做、保存工程 | Ctrl+Z、Ctrl+Y、Ctrl+S |
| 查看物件、刷点或传送门 | 右侧清单切换分类，双击条目定位 |

每次笔画或拖动算一次编辑，当前会话保留最近 24 步。导入场景时会优先把新图落点放到靠近中心的可通行格，建议手动移到合适的城镇位置。「新建」也可以只复制当前场景，或连同刷点和门一起复制。后一种方式会重分配本图门号，并保留对其他地图的目标引用。

## 工程与部署

- **保存**写入 `名字.ttworld` 和同级的 `名字.ttworld.assets`。两者共同构成可移植工程，请一起备份或拷贝。XML 保存名称、门、刷点和资源清单。资源目录包含场景文件、地表、物件与无损光照。已有文件替换时会留存旁边的备份。仅填写文件名引用的客户端音乐需另外保留。
- **双端导出**在选定目录下创建全新子目录，包含 `Client/Data` 和 `Server`。它不会写入运行服、客户端、ServerConfigs 或数据库。导出后再保存工程可记住最新的配置版本。编辑主窗口的移动菜单后，先保存主窗口数据再生成地图补丁。
- **应用到测试副本**前备份。将 Client 下的内容合并到测试客户端根目录，Server 下的内容合并到测试服根目录。保留其他未包含的文件。按部署环境同步普通服和城战服共用的配置，重新启动后检查中英文 M 菜单、进出地图、死亡重生、刷点、画面和音乐。
- **共享表是完整文件**。并行从同一个基线导出多张图，可能分到相同的地图、门、M 菜单编号，后应用的表也可能覆盖前一次修改。每合并一张图后，用最新的双端副本重新导出下一张。未发布工程的编号冲突可用「新建 → 复制场景、传送门和刷点」或命令行 clone 重新分配。已发布工程冲突时，从当前运行包重新载入该图核对。
- 原 `import_worlds.py --install` 依旧会按原始目录和固定清单重建场景及 `TT worlds begin/end` 区块。不要用它覆盖编辑后的测试副本。保留工程，在变更基础包后重新核对并导出。

本版使用现有 82–127 自定义编号、256 × 256 网格、每图 160 个通用模型槽和全局 512 行门表。模型槽位 0 对应 Object01.bmd，地图 ID 83 对应 World84。载入与双端导出针对已注册的自定义地图。外部模板需要 S6 地形和通用编号模型，依赖原版专用物件名的地图需要先转换。三维预览使用模型的静态姿势，NPC 与群怪以标记显示，未模拟客户端专属天气、动态水面、粒子和活动脚本。

## Agent 与命令行

在含有 `TitanDataStudio.exe` 和 INI 的目录打开 PowerShell。程序为 WinExe，使用管道等待结束并读取输出，退出码 0 代表成功。`--map` 后可加 `--config "D:\MU\studio.ini"` 指向另一套数据。输出路径需尚不存在。

```powershell
$studio = '.\TitanDataStudio.exe'
& $studio --map list | Out-Host
& $studio --map new .\Island.ttworld '晨曦岛' 'Dawn Isle' | Out-Host
& $studio --map gates .\Island.ttworld 4 | Out-Host
& $studio --map unpack .\Island.ttworld .\Layers | Out-Host
# 让 Agent 或绘图工具处理 Layers，再写到另一个工程。
& $studio --map apply .\Island.ttworld .\Layers .\Edited.ttworld | Out-Host
& $studio --map check .\Edited.ttworld | Out-Host
& $studio --map export .\Edited.ttworld .\Package | Out-Host
```

`unpack` 导出六个 PNG 和 `Objects.xml`。`apply` 仅读取存在的图层。左上角为 (0,0)，向右为 X 正方向，向下为 Y 正方向。高度、光照之外的标量层都用无损灰度，三个颜色通道取相同的字节值，避免调色或缩放。

| 文件 | 数值约定 |
| --- | --- |
| Height.png | 8 位图按灰度 × 1.5 MU。24 位图按 RGB 大端整数减 500 MU |
| Light.png | RGB 光照，工程保留无损副本，客户端导出为 OZJ |
| Attr.png | ATT 低字节。1 为安全区，4 和 8 为阻挡，不要保存运行时占用位 2 |
| Tile.png、Overlay.png | 基础和覆盖地表槽号，255 代表空覆盖 |
| Blend.png | 覆盖权重 0–255 |
| Objects.xml | 每行物件含 Type、X、Y、Z、RX、RY、RZ、Scale，使用 MU 单位 |

其他常用命令如下。`new`、`template` 和 `clone` 的末尾可选传一个目标地图 ID。

```powershell
& $studio --map extract 124 .\Extracted.ttworld | Out-Host
& $studio --map template 'D:\Art\World1' .\Garden.ttworld '花园' 'Garden' | Out-Host
& $studio --map clone .\Island.ttworld .\Next.ttworld '星岛' 'Star Isle' | Out-Host
& $studio --map tile .\Island.ttworld 0 .\Grass.png .\Painted.ttworld | Out-Host
& $studio --map model .\Painted.ttworld 0 .\Tower.bmd .\Decorated.ttworld | Out-Host
```

### 用脚本制作整张地图

已附带可直接打开的风铃屿工程。生成器只需要 Node.js 22.2+ 和已编译的 Studio，使用标准库创建材质、模型、地形与场景配置，再通过上述命令行组装和校验。

```powershell
node .\Examples\Windbell.mjs .\WindbellOutput
```

输出目录含源美术 Art、交换图层 Layers、可编辑工程和双端 Package。脚本可额外接收 EXE 路径和 INI 路径。使用新目录运行。
