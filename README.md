# 本地写作

「本地写作」1.4.5 是 Windows x64 桌面写作软件。四个板块可独立选择 Markdown 双栏或单栏，支持周期自动保存或手动保存、顶栏实时全文搜索、Markdown 导出、离线日历和整库备份。博客和诗歌支持文章标签。

## 双击运行

1. 在资源管理器中右键 `本地写作-win-x64.zip`，选择“全部解压”。
2. 打开解压后的“本地写作”文件夹，双击 `本地写作.exe`。保留所有随包文件，程序会从同一目录加载 .NET、WPF 和 SQLite 组件。
3. 首页四个入口会随窗口缩放。依次点击各入口，再点“返回首页”，也可以用 Tab 键切换焦点并按回车打开。
4. 点右上角“主题库”，选择“浅色”“深色”或“昔涟”，点“应用”。重开程序会沿用选择。

首次启动会在 `%LOCALAPPDATA%\本地写作\writing.db` 创建数据库。可在资源管理器地址栏输入 `%LOCALAPPDATA%\本地写作` 打开数据目录。更新前在 1.0.0 点“数据 → 备份数据库”，保存旧版备份并关闭旧版，再把新版解压到新文件夹。同一账户下首次运行会自动升级，并在数据目录保留一份经过校验的升级前快照。

## 阅读与编辑

- 打开右上角“设置 → 模块设置”，选择日记、博客、小说或诗歌，设置这一板块的 Markdown 开关。开启后使用源码和实时预览，关闭后使用单栏。每次点“返回”退一级，最终回到原来正在看的页面。
- “设置 → 通用设置”可关闭自动保存，或设定 1～300 秒的保存间隔。默认开启，每隔 2 秒提交当前稿件中最近一次已确认的修改。持续输入期间也会按期保存。
- “通用设置”可将正文显示字号设为 85%、100%、115%、130% 或 150%。字号同步作用于单栏、Markdown 源码、预览与阅读。启动默认页面可选择写作首页或四个板块之一，下次正常启动时生效。
- 选中已保存的作品默认进入阅读，正文按稿件格式显示。新作品按该板块的设置建立为 Markdown 或纯文本。单栏可直接修改既有 Markdown 稿件的原始标记。
- 标题按原字显示，正文支持 Markdown 标题、粗体、斜体、列表、引用、链接文字和代码。预览显示图片的替代文字。中文输入法选定候选后，输入会参与预览和保存。
- 第一版旧稿打开时保留星号、井号等原字。开着双栏时，点“编辑”可先看 Markdown 转换预览，再点“采用 Markdown”或“取消”。日记与小说的正文按手动换行分段，首行显示两个汉字宽的缩进，窗口造成的折行对齐正文左缘。
- 手动模式下，点击稿件旁的“保存”才会写入。点“阅读”、切篇、返回或关闭时如有修改，可保存、放弃或取消离开。写入失败后原文字和属性仍留在编辑区，可点“重试保存”。
- 手动模式下导出、备份如遇未保存稿件，可使用已保存版本，或选择先保存再继续。打开搜索、设置和标签表单可保留正在写的稿件。

## 写日记

1. 从首页进入“日记”。月历从最早一篇日记所属年份的 1 月 1 日到本机当前年份加五年的 12 月 31 日，空库从本年开始。可点月份标题跳转日期。点“补写日记”或用已有日记的“改期”选择更早日期，月历会随保存结果扩大。
2. 点“新建日记”，在右侧填写标题和正文。当天可以写多篇，点中间列表可以切篇。
3. 月历圆点表示该日有日记。点“改期”并选定新日期后，日记会移动过去，月历和当天列表会随之刷新。
4. 点击日期查看下方日期详情，列表会显示全部事件名称和对应农历。月格用颜色方块和事件首字标注，日记圆点独立显示。元旦、春节等系统节日只读，用户同名事件可以单独编辑和删除。
5. 按当前保存设置写入稿件。切篇、换日、返回首页或退出时会处理未保存修改。
6. 点“日期 → 添加事件”，输入名称，勾选“每年同月同日”并确认。程序在窗口显示的公历年份范围内批量添加，自动跳过同日期同名的用户事件。2 月 29 日只添加到闰年。每笔生成记录可单独编辑或删除。
7. 删除或改期导致月历范围缩小时，范围外的事件仍保存在库内并随备份和全量导出保留。农历与清明的完整离线资料覆盖公历 1901 至 2100 年，超出覆盖的日期会在详情提示。

## 写博客

1. 从首页进入“博客”。首次打开时左栏只有“全部”。点“新建文章”后，在编辑区写标题和正文。
2. 点“添加类别”创建分类。选中左栏的类别可筛选、改名或删除，也可以在编辑区的“类别”下拉框给文章归类。当前在某个类别中时，新文章沿用该类别。在“全部”中新建时，文章初始为未归类。
3. 文章列表每行显示标题、数字优先级和创建时间。新文章默认为 128。“全部”和各类别中，数字越小越靠前，同级按创建时间从新到旧，同一时间按作品 ID 升序。正文编辑保留作品原创建时间。
4. 在“优先级（0～255）”中键入或粘贴整数，按回车或离开输入框提交。有效修改会刷新列表并保持当前文章选中。输入无效时，界面会提示并恢复上一个有效值。删类别会将文章转为未归类，仍可在“全部”查看。
5. 按当前保存设置提交正文、优先级、类别和文章标签。手动模式下这些属性随稿件一并保存。

新版首次打开旧库时，旧的高、中、低分别转换为 0、128、255。新版备份中的数字按原值恢复。单篇和全部 Markdown 导出均写入数值优先级。

## 写小说

1. 从首页进入“小说”，在“AI 创作”或“本人创作”中点“新建书”。两个栏目的书架分别显示各自的书，允许重名。
2. 点书卡打开目录。点“新建章节”，新章会加入目录末尾。选中目录中的章打开阅读，点“编辑”修改标题和正文。书名可在书内通过“修改书名”更改。
3. 选中章节后点“上移”或“下移”。目录首章的“上移”和尾章的“下移”不可用。
4. 从章节点“返回章节列表”可继续浏览当前书的章节，再点“返回书架”。切章、切栏、返回和关窗时会按当前保存设置处理稿件。
5. “删除章节”会提示章节标题。“删除整书”会提示书名及将删除的章节数。确认后删除该书和它的章节。

## 写诗和读诗

1. 从首页进入“诗歌”，打开“未归类”或一个自建诗集，点“新建诗作”。也可以从“收藏”点“新建诗作”，新稿放入“未归类”。标题、正文和诗作属性按当前保存设置提交。
2. 在“编辑”模式可选择体裁、排版和所属诗集。体裁可留空，默认排版为居中。“左侧缩进”会调整显示位置，正文中的换行、空行和空格会保留。
3. 开启诗歌双栏后，预览与阅读使用相同的诗行、空行和排版规则。词按作者的分节空行划分，连续空行和手动换行保留。窗口宽度变化时，显示内容会重新折行。诗集中的体裁下拉框用于筛选列表。
4. 点“收藏”后，可从左栏“收藏”打开诗作。取消收藏后，仍可在原诗集找到它。“随机读诗”从全部已保存诗作中抽取，当前诗集、体裁筛选或收藏选择均不影响抽取范围。
5. 可以改名或删除自建诗集。确认删除后，原诗集的诗作移入“未归类”。要删除单首诗作，请用编辑区的“删除诗作”并核对标题。

## 标签、搜索和导出

1. 打开一篇博客或诗作，点顶栏“标签”，每行填写一个名称并确认。可从作品列表的“全部标签”选择标签，与类别、诗集和体裁条件同时使用。手动模式下还需点稿件的“保存”。旧日记和章节的历史标签随导出和备份保留。
2. 在顶栏输入关键词，即可查看实时结果。从首页搜索会查全库，从板块内搜索默认查当前板块，可勾选“全部板块”。标题、正文和博客／诗歌的文章标签支持单字、短语和百分号等字面匹配。
3. 点候选可打开对应作品。只命中标签时会突出对应标签，只命中 Markdown 语法时会定位源码。同名章节可看书名。点“返回搜索结果”保留当前关键词，候选页再点“返回”回到来源页。
4. “数据 → 导出单篇”可选择 Markdown 文件位置。文件使用无 BOM 的 UTF-8，写入标题、标签、适用的作品信息和已保存的原正文。
5. “数据 → 全部导出”会在所选位置新建一个导出文件夹，内含日记、博客、小说和诗歌。小说按栏目与书组织，章名前有顺序号，诗歌按诗集组织。日记目录的 `日期事件.md` 也列出没有日记的日期。重复导出会得到另一个文件夹，失败提示会显示出错路径和已完成数量。

在“设置 → 通用设置”选择 Markdown 导出默认目录后，单篇和全部导出的选择器会从该目录打开，仍可另选位置。用“清除选择”恢复为每次选择。目录已移动或无法写入时，导出会提示重新选择。

诗歌的排版选项写在文件信息中，Markdown 正文保留原有诗行、空行和空格。外部阅读器按其自身规则渲染。

## 主题和本地背景图

“昔涟”预设使用粉色花枝、双细线和粉紫渐变边框。开源版在首页使用粉紫渐变卡片，悬停时可见淡入、边框和箭头反馈。个人构建可使用本机已有的剧情截图。相关素材和适用范围见[昔涟主题素材与色板](src/LocalWriter/Themes/Cyrene/来源与色板.md)。

1. 点“主题库”，选中一个预设作为起点，再点“新建”。可以调整四个页边、背景色、面板色、文字颜色、强调色和搜索命中颜色。已有自定义主题可选中后点“编辑”。
2. 用“选择本地图片”导入 PNG 或 JPEG。程序会保留一份受管理的图片，随后可移动原始照片。编辑窗口右侧可预览；点“保存并应用”才会提交。
3. 自定义配置位于数据目录的 `themes\<id>.json`，图片位于 `themes\images`。可用记事本编辑 UTF-8 JSON，再打开主题库载入。备份时会检查并同步手工改动。字段说明和可直接修改的配置见[主题字段与样例](开发任务/第二轮迭代/主题字段与样例.md)。

## 备份、恢复与换电脑

1. 点“数据 → 备份数据库”，选择本机位置。程序会同步主题文件，再生成一个经校验的 `.db` 快照。成功提示列出路径、作品数量和当前主题名称。
2. 在同一台电脑或另一台电脑打开新版，点“数据 → 从备份恢复”，选择该 `.db`。核对来源、将被替换的写作库和主题，再确认或取消。自定义 JSON、图片、保存设置、编辑开关和用户日期事件随备份恢复，系统节日由新版重新计算。
3. 恢复后回到首页。默认数据目录里的 `writing.before-restore.db` 是上一次替换前的写作库，可从同一菜单恢复该快照。
4. 第一版的备份会在副本上升级，并恢复旧稿的原字显示和深浅设置。恢复中断后，重启会重新打开经过校验的原库并核对主题目录。每个数据目录只允许一个进程打开。
5. 若需回到 1.0.0，先备份新版的最新数据，再关闭新版。将升级前的 1.0.0 备份复制到独立目录并命名为 `writing.db`，用 1.0.0 程序和该目录启动。升级后新增内容仍保存在新版数据和备份中。

用阶段测试作品练习恢复时，可在已解压的程序目录打开 PowerShell，用一个新建的独立路径启动。

```powershell
& ".\本地写作.exe" --data-directory "$env:TEMP\本地写作-验收"
```

## 从源码启动与打包

源码构建使用 .NET 10 SDK。第一次还原需要访问 NuGet。将源码 ZIP 解压后，在包含 `src` 文件夹的目录打开 PowerShell，逐行运行。

```powershell
dotnet restore .\src\LocalWriter\LocalWriter.csproj -r win-x64 -p:SelfContained=true --locked-mode
dotnet run --project .\src\LocalWriter\LocalWriter.csproj -r win-x64 -p:SelfContained=true --no-restore
```

使用同一次还原的结果发布自包含 x64 包。

```powershell
dotnet publish .\src\LocalWriter\LocalWriter.csproj -c Release -r win-x64 --self-contained true --no-restore -o .\发布\本地写作
Compress-Archive -Path .\发布\本地写作 -DestinationPath .\发布\本地写作-win-x64.zip -Force
```

## 重跑开发者验证

```powershell
dotnet restore .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj --locked-mode
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --input
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --stage2
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --diary
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --stage3
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --stage4
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --stage5
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --stage6
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --stage7
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --round2-step1
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --round2-markdown
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --round2-themes
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --editor-width
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --blog-priority
dotnet run --project .\tests\LocalWriter.Stage1Checks\LocalWriter.Stage1Checks.csproj -c Release --no-restore -- --home-layout
```

不带参数的命令复跑阶段 1 基础检查。`--input` 打开中文输入检查窗口。`--stage2` 至 `--stage7` 可复跑各阶段验证，其中 `--stage7` 覆盖数据库备份、恢复回退、进程互斥和最终写作流程。`--diary` 打开用于输入法复验的独立日记窗口。用中文输入法在甲篇输入“窗外下雨了”并选定，马上切到乙篇输入并选定“屋里灯亮了”，然后立即关闭窗口。终端会输出从库中读回的两篇正文。验证使用系统临时目录中的 SQLite 库，正常退出时清理临时库。

首页窗口布局复测见[首页入口自适应验收记录](开发任务/首页入口自适应验收记录.md)。博客数字优先级见[博客优先级验收记录](开发任务/博客数字优先级验收记录.md)，双栏布局见[页宽修复验收记录](开发任务/编辑界面页宽修复/页宽修复验收记录.md)。第一版与第二轮记录见[开发任务总表](开发任务/00-从这里开始.md)和[第二轮最终验收记录](开发任务/第二轮迭代/第06步-最终验收记录.md)。

第五次修改的回归、兼容样本和使用者走查见[第五次修改验收记录](开发任务/第五次修改验收记录.md)。

解压第五次验收资料后，可运行 `--fifth-revision`，再依次传入解压后的“独立兼容样本”目录和本机截图输出目录。回归会从兼容备份复制数据到临时库。

## 开源许可

本项目自行编写的源码、界面绘制和项目文档以 [MIT 许可证](LICENSE) 发布。第三方依赖及其通知沿用各自的许可，离线日历日期的来源见[日历资料说明](src/LocalWriter/CalendarData/README.md)。

昔涟主题的游戏剧情截图、封面及角色相关素材归各自权利人所有。公开源码包含主题实现、花边和渐变配色，个人版的游戏图片没有纳入 MIT 许可或源码提交。
