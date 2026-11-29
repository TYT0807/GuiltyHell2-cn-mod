# 数据格式与自行修改

改完直接重跑 `install.bat` 就行：安装器是按内容比对的，只有和当前文件不一样的条目才会写回去。

---

## `data/tables/<表名>.json`

对应游戏里的 `chinese_s_<表名>` 资源包。

```json
{ "values": { "item_potion": "治疗药水", "menu_save": "   " } }
```

- 键是游戏自己的 asset / database key，不是原文。原文留在玩家自己电脑里。
- 值就是显示文本。值是**纯空格**表示"把这条抹掉"，安装器会照样写。
- 一个键都没有的表不会生成文件；表名对不上游戏里实际存在的包时，安装器会打印
  `the game has no such table here - skipped` 并跳过。
- 这些文件是 `tools/build_data.py` 从"打好补丁的包 vs 原版包"直接 diff 出来的，不是手写的；
  如果你要重新生成，见下面的[开发侧](#开发侧)。

## `data/dialogue/<脚本名>.txt`

对应 `Messages/Chinese_s/<脚本名>.txt`。就是游戏剧本本身，明文，可编辑。

- 编码 UTF-8，**不带 BOM**（游戏自己读的时候带 BOM，安装器写回时会补上），行尾 CRLF 原样保留。
- 行首的 `*标签` 是脚本锚点。安装前会拿你自己游戏里的日文/英文版核对：
  如果超过 `max(2, 锚点数/10)` 个标签在玩家那边找不到，这份文件整份跳过并报告——
  这是防止把不同版本的剧本硬塞进去导致游戏跳戏。
- 正文里的 `@说话人` 之类的 token 不要动，那是立绘和头像的引用。

### 哪些假名会上屏

`Line.cs` 读行的顺序决定了这件事，照它来判断就不会把键当漏翻改掉：

1. `--` 出现在行首 → 整行丢弃；出现在行中 → 从那里截断，后面是作者注释。
2. 截断后仍以 `*`（锚点）、`$`（记忆函数）、`@`（立绘）开头的行是指令，不渲染。
3. 正文里的 `<...>`：`sprite` / `sm` / `result` / `goto` / `branch` / `temp` / `sound` / `mul` /
   `quit` / `wait` 是命令，参数是资源名与存档判定键（`^愛の森^`、`steprange^ハイデル1^病気の子ども^1^4`
   这类），保持原样才有剧情分支；`color` / `size` / `b` / `alpha` 是样式，**标签体里**的文字要翻。
4. 选项 `<[是],[否],goto@hasflag^…>`：方括号里的是玩家看到的按钮文字，方括号之外的是跳转目标。
   方括号内容以 `\s_` / `\so_` / `\yd_` 开头时是查表键，不是文字——`[\s_買い物をする]` 对应
   `chinese_s_story` 的 `_買い物をする` = `购物`，`[\so_増築]` 对应 `o_増築` = `扩建`，
   `[\yd_cancel]` 对应 `chinese_s_system` 的 `d_cancel` = `取消`。官方汉语已经答好了，翻它等于改键名。
   这三个前缀之外没有键：`\p` 是排版符，官方自己的中文值里就在用它（`hlog` 的
   `"\p{a}的肛门被\p{e}的肉棒侵犯了……。"`），所以 `casinoh.txt` 的 `<[\p舔],[逃跑]>` 是正文。
   剧本里一共 27 个这类查表键，装机后逐个查 `chinese_s_*` 表都能取到中文值，一个都没落空。

所以 `grep` 假名会在 `data/dialogue` 里报出 2615 行，其中 2419 行是上面 1–3 类。要一份能当验收
依据的清单，跑 `python tools/check_residue.py`：它只报真正会上屏的，未知标签名一律拦停。

## `data/dll_literals.json`

```json
{ "rows": [ { "pass": "patch_assembly_ui7", "from": "思い出", "to": "回忆录" } ] }
```

- `from` / `to` 的**字符数必须完全相等**（`#US` 堆里字符串带长度前缀，长度变了就是坏文件）。
  短的中文用尾部空格补齐，安装时会校验并拒绝不等长的行。
- 顺序有意义：同一个原文在多个历史轮次里被改过，按轮次顺序排下来，最后一次生效。
- 某条 `from` 在你的游戏版本里不存在，安装器只会报告"N label(s) not present in this build - left
  alone"，不影响其他条目。

## `data/known_good.json`

版本闸门，只是信息，不是开关：

```json
{ "files": {
    "Assembly-CSharp.dll": { "pristine_sha256": "...", "patched_sha256": "..." },
    "chinese_s_system":   { "pristine_sha256": "...", "patched_sha256": "..." }
} }
```

- `pristine_sha256`：作者那边"原版"的哈希。当前 DLL 既不等于它、也不等于 `patched_sha256` 时，
  安装器拒绝动 DLL（说明你装了别的 mod），并提示先用 `restore.bat`。
- 资源包那一侧不做哈希闸门，只看实际键值差异——因为官方更新和玩家装过的版本都会让哈希漂移，
  按内容判断更准，也天然幂等。

## `data/art/baked.json` 与 `data/art/help.json`

图里画死的文字的重绘配方。**不含任何游戏像素，也不含任何从游戏里抄出来的文案**——只有贴图/Sprite
的**资源名**、我们量出来的矩形、擦除方式，和我们写上去的中文。资源名是索引，本身可能是日文
（`OBJ_ミレーのカジノ`、`仮置き工事中1`），和 `data/tables` 的键、`data/dialogue` 的文件名同一类：
它只用来在**你自己那份游戏**的 `.assets` 里定位对象，不会上屏。像素在安装时从玩家自己那份 `.assets` 里读
（`src/gh2mod/artgen.py`），产物写到游戏根目录的 `_tex_cn/`、`_help_cn/`。

```json
[ { "asset": "raberu_comp", "container": "sharedassets23",
    "regions": [ { "box": [x0, y0, x1, y1], "clip": [x0, y0, x1, y1],
                   "cn": "魔女协会地下", "method": "alpha", "pad": 2 } ] } ]
```

- `baked.json` 用 `asset`（贴图名，运行期 `BakedTextFixer` 按同名 PNG 匹配）；
  `help.json` 用 `sprite` + `width`/`height`（帮助插图是 Sprite，同名不同尺寸的 `resurrection1`
  靠尺寸区分，缺尺寸闸门就会把书页糊到图标上），`container` 默认 `resources`。
- `box` 是取字色/算墨迹掩膜的范围，`clip` 是真正擦除并填入中文的范围；两者不给同一个框是为了
  让采样避开描边。`clip` 在建配方时已经算死，安装期不再需要任何几何文件。
- `method` 是擦除模型，五种各对应一类底图：`alpha`（字是独立 alpha 通道）、`band`（纯色底横条）、
  `fill`（整块填充色）、`flatten`（按行剖面重建底色）、`median`（中值底 + cv2 inpaint）。
  每个区域都显式带 `method`，代码里没有"默认值"，所以配方改了不会静默换算法。
- 其余键是排版微调，全部可选：`color`/`stroke`/`stroke_color`/`pad`/`grow`/`dil`/`radius`/
  `alpha_thr`/`expand`/`expand_y`/`strength`/`blur`/`feather`/`seed`。`seed` 只影响 `flatten`
  的噪点，写死是为了第二次安装产出的字节和第一次一样（幂等）。
- 字体是 `data/art/font.otf`（思源宋体 SC Light 的 311 字形子集，OFL-1.1，许可证在 `data/art/OFL.txt`）。它是修改版，所以内部名字按 OFL 的保留名称条款改成了 `GH2 CN Serif Subset`；`artgen.py` 只按路径加载，不读这些字段。
  区域里出现的新汉字必须先补进子集，否则 `fit_font` 会画出豆腐块。

## `MOD-backup/manifest.json`（装完之后生成在游戏目录里）

```json
{ "version": 1, "created": "2026-01-01 12:00:00",
  "files": { "GuiltyHell2_alpha_Data/Managed/Assembly-CSharp.dll": { "sha256": "…", "size": 6123456 } } }
```

- 键是**相对游戏根目录**的路径（正斜杠），不是一个绝对路径——清单本身也住在游戏目录里。
- 第一次改某个文件之前，原件复制进 `MOD-backup/files/...`，**写一次，永不覆盖**——所以哪怕你中途
  更新过游戏，备份里 still 是最初那份原件。
- `added: true` 表示这个文件是本 MOD 新建的（例如资源包里的新键不算，但 `GH2EncyTabs.dll` 算），
  `restore.bat` 会直接删除它。`absent: true` 同义：改之前这个位置本来没有文件。
- `lost: true` 表示：安装时这个文件**已经**是本 MOD 打好的成品，而清单里没有它的原版记录（`MOD-backup\`
  被删过，或者这份游戏本来就是别人改好的）。这种情况安装器**不会**把补丁后的字节当成原件复制进备份
  ——那会让 `restore.bat` 装作还原成功、实际什么都没变。它只记一条 `lost`，在预检时和还原结束时
  各点名一次：这些文件在这台机器上已经没有原版可还了，要回日文原版只能重装游戏本体。

### 哪些文件在备份丢了之后仍然能还原

判断"这堆字节是不是我们写出来的"靠的是 `known_good.json` 里的 `patched_sha256`，而它只覆盖
`Assembly-CSharp.dll` 和 24 份 `chinese_s_*` 资源包（273 个待改文件里的 25 个）。剩下两类另有办法或没办法：

- `RuntimeInitializeOnLoads.json` **不需要备份也能还原**：我们对它做的事只有往 `root` 列表尾部加一条
  `GH2EncyTabs` 注册，而 Unity 自己就是按 `indent=4` 写这个文件的，所以"删掉我们那条再序列化"能
  逐字节还原原件。`step_unregister()` 在还原末尾无条件跑一遍这个剥离，并且只在"文件能被我们
  写出来"（round-trip 稳定）时动手——格式对不上就原样保留并说明，绝不为了干净而重排别人的文件。
- `data/dialogue/*.txt` 那 247 个剧本**没有这个保障**：原件是作者写的日文/官方中文，我们不分发，
  也就无法在玩家删掉 `MOD-backup\` 之后把它变回来。脚本内容本身分不出"我们的改写"和"官方原文"
  （唯一可靠的办法是往剧本里埋标记行，那会改到 247 个文件的字节，我们没做）。所以这一类走的是
  预检点名 + 还原时如实报告，而不是假装成功。

---

## 开发侧

仓库里可复现整条链的脚本（都需要你自己有这款游戏）：

| 脚本 | 作用 |
| --- | --- |
| `tools/build_data.py` | 从游戏现场重新导出 `data/tables`、`data/dialogue`、`data/known_good.json` |
| `tools/extract_dll_literals.py` | 汇总历轮 `#US` 替换脚本，按实际执行顺序生成 `data/dll_literals.json` |
| `tools/selftest.py` | 造一棵假游戏树，跑 安装 → 重复安装 → 还原，逐条断言 |
| `tools/package.py` | 组装 `dist/GuiltyHell2Mod.zip`（内置 Python 运行时 + `gh2il.exe`） |
| `tools/check_repo.py` | 提交前的闸门：不允许游戏文件、本机路径、凭据进仓库 |

`dotnet build src/Gh2Il` 出 `gh2il.exe`；`dotnet build src/EncyTabs` 出 `GH2EncyTabs.dll`。两者都不
引用游戏的任何程序集（`GH2EncyTabs` 用 `Private=false` 的引用只读接口签名），所以你可以在没有游戏
源码的情况下编译。
