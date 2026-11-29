# 贡献与二次修改

这个仓库是公益项目，**我们不承诺长期维护**，所以把"自己拿走改"的路径写清楚。你可以完全绕开我们：fork → 改 → 自己发 Release，唯一请求是在你的 README 里留一句源仓库地址（MIT 也要求保留 `LICENSE` 与版权行）。

## 四条硬规矩

1. **不准提交任何游戏文件。** `GuiltyHell2_alpha.exe`、`Assembly-CSharp.dll` 原件、`.unity3d` 资源包、贴图、音乐、剧本原文，一个字节都不行。分发游戏内容才是会连累作者的事，本项目的全部效果都在玩家自己持有的副本上就地生成。
   提交前跑闸门：

   ```bash
   python tools/check_repo.py
   ```

   它会拒绝游戏产物、超大文件、二进制内容，以及任何本地绝对路径 / 用户名 / 邮箱 / 令牌。退出码 1 就是不要推。
2. **等长替换不要破。** `data/dll_literals.json` 里每条 `from` / `to` 必须字符数完全相同（`#US` 字符串堆是原地覆盖，长度一变就毁文件）。`tools/selftest.py` 会验。
3. **改数据要能复现。** 翻译文本请改 `data/tables/*.json`、`data/dialogue/*.txt`，不要直接改别人机器上的游戏文件；格式说明见 [docs/FORMATS.md](docs/FORMATS.md)，逐条改动见 [docs/CHANGES.md](docs/CHANGES.md)。
4. **键不要译，注释不要当漏翻。** 剧本里大量假名根本不上屏，改了就坏功能：`@ブラン` 是立绘资源名，`*节名` 与 `<...>` 里的 `^愛の森^`、`steprange^ハイデル1^病気の子ども^` 是存档里的判定键，`--` 之后是作者注释，`[\s_買い物をする]` 是查表键（`chinese_s_story` 里 `_買い物をする` = 购物，官方汉语已经答好了）。查表键只有 `\s_` / `\so_` / `\yd_` 三个前缀，别把 `\p` 也算进去——那是排版符，官方自己的中文值里就在用。要判"这句玩家看不看得见"，跑 `python tools/check_residue.py`——它照 `Line.cs` 的读取规则过一遍，只有它报出来的才需要译。

还有一条不是规矩、是请求：请在你 fork 的说明里保留"作者提出即下架"这句承诺（原文在 `NOTICE` 末尾和 README 的「关于授权」一节）。我们做这个补丁时没有事先取得作者授权——联系入口其实存在于游戏自带的 `readme.txt` 里，只是我们没走这一步——所以至少把姿态留在包里，跟着代码一起传下去。

## 想改哪一块

| 目标 | 入口 |
| --- | --- |
| 道具 / 技能 / 角色 / 系统提示等文本 | `data/tables/<表名>.json`（键 → 中文），键就是游戏数据库的 key |
| 剧本对白 | `data/dialogue/<脚本名>.txt`，UTF-8 无 BOM，保持原有换行与锚点行数量 |
| 写死在程序里的按钮 / 状态标签 | `data/dll_literals.json`，**顺序有意义**，且必须等长 |
| 界面行为（页签、立绘、小地图、排版） | `src/gh2mod/steps.py` 的 6 段有序 IL 阶段（配套工具 `bin/gh2il.exe`），与运行时补丁 `bin/GH2EncyTabs.dll`（C# 源码在 `src/EncyTabs/`，`Hooks.cs` 是入口） |
| 安装流程 / 备份还原 / 版本闸门 | `src/gh2mod/__main__.py`、`src/gh2mod/support.py`、`src/gh2mod/usheap.py` |

版本闸门 `data/known_good.json` 记的是我们验证过的那一版游戏哈希。作者更新版本后，**闸门会主动拦停**而不是乱改——这是设计如此。要适配新版，请在你自己机器上重新测量哈希并说明对应哪个 Part。

## 本地验证

```bash
python tools/selftest.py          # 安装→回读→还原，全绿才算过
python tools/check_residue.py     # 有没有日文真的会被玩家看见
python tools/test_wizard.py       # 选目录的向导：没有明确的 y 就一个字节都不能写
python tools/package.py           # 组装 dist/GuiltyHell2Mod.zip（内嵌运行时）
python tools/check_repo.py        # 发布前闸门
```

`tools/test_wizard.py` 是 `selftest` 的一环，它把 `_wizard` 的每条退路都走一遍（q / 确认时答 n / 空回车 /
序号越界 / 选了个没有 `GuiltyHell2_alpha.exe` 的目录），断言全部返回"不装"。改这个向导的时候记得连它一起改——
这条测试是可以被反向验证的：把 `_confirm` 改成永远返回真，它就应当变红。

`tools/` 里还有几个开发侧脚本（`build_data.py`、`extract_dll_literals.py`）需要指向你本机的游戏安装目录，通过 `tools/dev_paths.json` 或环境变量 `GH2DEV_GAME` 提供——这个文件是 gitignore 的，不要提交，也不要把它写进任何文档里的绝对路径。

## 调试用的开关（玩家机器上永远点不着）

`src/EncyTabs/` 里那几个 `*Smoke.cs`、`UiAudit.cs`、`UiTextAudit.cs` 会往游戏根目录写
`_r??_*.png`、`_encytabs_*.txt` 这类转储，用来做我们自己的实机核对。它们全部由 `Hooks.Boot()` 按
**游戏根目录里是否存在某个 `_*.flag` 文件**来决定跑不跑（`_encytabs_selftest.flag`、
`_mapgensweep.flag`、`_bakedtest.flag`……见 `Hooks.cs`），正常安装既不带这些 flag，也不会创建它们，
所以这些代码在玩家那边是死路。你要自己复现我们的截图/转储，就照名字建一个 flag 文件再启动游戏。

`tools/package.py` 的 `audit_zip()` 因此额外断言：zip 里**不允许**出现任何 `.flag`、`.pyc`、日志，
也不允许出现游戏素材形状的文件（`.unity3d` / `.assets` / 贴图 / 音频 / 视频）——它检查的是打好的
zip 而不是暂存目录，因为打包还会再过滤一遍，只有产物才是玩家拿到的东西。

## PR

- 一个 PR 只解决一件事，描述里写清"改了哪个界面/哪张表、怎么验证的"。
- 涉及文本改动，请顺手说明术语依据（原作是日文优先，术语得跟数据库一致）。
- 我们会看，但不保证及时；没合并不影响你自己发版。

## 要仓库权限

如果你打算长期维护某个方向（比如繁中、另一个游戏版本的适配、或者接管某块我们不会再动的代码），开一个 Issue 说明你想做什么、打算做到什么程度，我们可以加 collaborator。我们不欢迎为了转手分发而申请权限的账号。
