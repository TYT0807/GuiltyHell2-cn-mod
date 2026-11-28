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

## `MOD-backup/manifest.json`（装完之后生成在游戏目录里）

```json
{ "files": { "<绝对路径>": { "backup": "<相对备份路径>", "added": false } } }
```

- 第一次改某个文件之前，原件复制进 `MOD-backup/files/...`，**写一次，永不覆盖**——所以哪怕你中途
  更新过游戏，备份里 still 是最初那份原件。
- `added: true` 表示这个文件是本 MOD 新建的（例如资源包里的新键不算，但 `GH2EncyTabs.dll` 算），
  `restore.bat` 会直接删除它。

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
