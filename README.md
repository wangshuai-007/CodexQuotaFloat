# CodexQuotaFloat · Codex 额度水位

Windows 原生桌面浮窗：用水位查看多个账号的 Codex 剩余额度，悬停查看详情，保持低干扰。

支持 **CPA 管理额度 / 本地 Codex 认证**，可接入 **CPA Usage Keeper** 查看最近 Token 流量。首次使用演示数据，不自动连接服务。

## 界面预览

以下均为程序离线渲染的**匿名演示数据**，不是实际账号截图。

| 水柱与单账号详情 | 最近60秒 Token 流量 |
| --- | --- |
| ![悬停查看账号](docs/screenshots/account-hover.png) | ![流量悬停详情](docs/screenshots/traffic-hover.png) |

![点击展开全部账号](docs/screenshots/account-list.png)

单栏保留百分比；多栏顶部仅显示周期标签，悬停查看总体百分比。有月额度时自动增加 **m**，最多显示 **5h / 7d / m**；仅月额度账号只显示 **m**。

![三种水位模式](docs/screenshots/water-modes.png)

### CPA 全局 Fast

连接 CPA v8 管理额度后，右键水柱，点带闪电的 **开启 CPA 全局 Fast**。服务器确认已保存规则后，水柱会亮起 **FAST** 徽标，液面下会有小气泡上浮，不改变液面或额度百分比。开启减弱动效时仅显示静态气泡。

![CPA Fast 右键菜单项与启用后的水柱](docs/screenshots/cpa-fast.png)

在 **设置 → CPA 管理额度 → 定时关闭 Fast** 选择日期和时刻。手动开关不会取消预约；若到时浮窗已退出，下次启动并连接 CPA 后会补关。

![按本机时间预约一次关闭 Fast，示例为 22:30](docs/screenshots/fast-schedule.png)

Fast 规则作用于同一台 CPA 上匹配 `codex` 协议及 `gpt-*` 的请求，可能更快消耗额度。定时关闭只处理浮窗认得的自建规则；符合条件的无标记规则可手动确认后关闭。详见 [Fast 配置与排错](docs/configuration.md#cpa-全局-fast)。

## 下载与启动

从 [GitHub Releases](https://github.com/wangshuai-007/CodexQuotaFloat/releases) 下载 Windows x64 发布包：

| 产物 | 适用情况 |
| --- | --- |
| `CodexQuotaFloat-版本-win-x64-setup.exe` | **推荐**。当前用户安装包，包含 .NET 10 Desktop 运行时，支持覆盖升级 |
| `CodexQuotaFloat-版本-win-x64-self-contained.zip` | 便携版，包含 .NET 10 Desktop 运行时，无需另装 .NET |
| `CodexQuotaFloat-版本-win-x64-framework-dependent.zip` | 轻量版，需要 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) |
| `SHA256SUMS.txt` | 安装包和两个 ZIP 的 SHA256 校验值 |

要求 Windows 10/11 x64。运行安装包按向导安装；使用 ZIP 时，完整解压后双击 `CodexQuotaFloat.exe`，不要只复制 EXE。首次显示演示额度，右键水柱或托盘进入设置切换真实来源。便携版更新前先从托盘退出旧程序，再替换完整程序目录；设置保存在程序目录之外。

发布包未数字签名，Windows可能提示未知发布者。请核对来源和校验值，不要全局关闭安全保护。自包含包的运行时随应用版本更新，不依赖系统升级，建议使用最新发布包。[微软自包含发布说明](https://learn.microsoft.com/en-us/dotnet/core/deploying/)

## 功能与操作

- **额度水位**：可选5小时、7天或左右双水位；有月额度自动增加紫色m栏，仅月账号只显示m，各周期独立按有效账号等权平均。
- **账号线**：蓝色5h剩余、绿色周剩余、橙色7天已过时间；仅月额度账号用紫色上方线显示月剩余、橙色下方线显示月已过时间。悬停可查看百分比；不知道重置时间时，月已过时间显示“—”。
- **悬停逐账号详情**：上下移动查看对应账号；滚轮切换，同屏最多10组线，更多账号可滚动。
- **点击展开账号列表**：悬停账号行可置顶、移到最后或拖动。默认只改变本地顺序；开启「按 CPA 优先级排序」后，移动账号会修改服务器路由优先级。
- **排除单项汇总**：点击账号进度条，灰色项显示「不计入汇总」；再点恢复。例如排除「月已过时间」不影响「月剩余」。选择仅保存在本机，不影响 CPA 路由。
- **桌面浮窗**：48×296逻辑像素，支持边缘停靠、置顶、多显示器及不同缩放。
- **跟随 Codex**：附着客户端，最小化或完整覆盖时隐藏；拖动水柱保存相对窗口位置。超出屏幕边缘时临时移入可用区域，完全出屏时回到 Codex 所在屏幕，不改写已保存的偏移。
- **最近 Token 流量**：界面每秒更新，Keeper 每5秒取数，本地 session 和 CPA 只读快照仍每秒取数；悬停显示最近60秒总量和12格趋势，不展示请求次数。

| 操作 | 行为 |
| --- | --- |
| 悬停 / 上下移动 | 逐账号详情；顶部总体额度，底部流量 |
| 滚轮 / ↑ ↓ | 切换账号及滚动视口 |
| 点击 / Enter / Space | 展开或收起全部账号列表 |
| 拖动水柱 | 独立模式可屏幕边缘吸附；附着模式保存相对位置 |
| 右键水柱 | 打开图标轮盘，悬停看说明；退出在圆心，绿色圆点表示已开启 |
| 右键水柱 → CPA 全局 Fast | 开启或关闭 CPA v8 的浮窗 Fast 规则 |
| Escape | 收起详情 |
| F5 | 刷新，修正认证后重试 |
| Ctrl+, | 设置 |
| 托盘双击 | 显示浮窗，不清除跟随选项 |
| 账号行 Alt+↑ / ↓ | 按当前排序模式上移或下移账号 |

跟随默认关闭，仅识别桌面客户端，不跟随网页或CLI控制台。附着时主浮窗和全部列表不做全局置顶；鼠标悬停的账号、总体额度和流量提示卡始终置顶且不抢焦点，移出后按原延迟收起。独立模式的置顶偏好保留；找不到客户端或无法附着时自动独立显示，之后继续尝试附着。不控制、移动或最小化Codex，不建立跨进程Owner。

### Codex Hook 关联启动

开启跟随后，程序自动配置用户级 `SessionStart` 启动检查：**未运行则后台启动，已运行则静默跳过**。关闭跟随只移除本工具的钩子，保留其他配置。

![Codex客户端设置中的Hooks入口和本工具的SessionStart开关](docs/images/codex-hook-client.png)

1. 浮窗设置中勾选 **跟随 Codex 客户端显示/隐藏**，保存。
2. 在 **Codex 客户端 → 设置 → Hooks → User config**，找到 `SessionStart` 下的 **CodexQuotaFloat: 检查浮窗启动**，审核并信任，确认开关开启。
3. 退出浮窗，在 Codex **新建聊天并发送首条消息**，验证自动启动。

设置页自动检测钩子的信任与启用状态：已信任且启用时不显示提示，未就绪时显示原因及 **重新检测** 按钮；保存后再次检测，不会自动授予信任。

**这不是客户端进程启动事件。** 本机引擎实测首次发送消息后执行钩子，仅打开客户端或空白聊天不保证触发，也不是每条消息都会检查。首次添加、更新命令或移动程序目录后需审核信任；`modified` / `untrusted` 状态不会因新建会话而自动变成可信。

图中红框标出客户端的 Hooks 入口和本工具的启用开关；开启开关不等于已完成信任审核。配置位置、更新迁移、关闭方式和排错见 [Hook 关联启动图文指南](docs/codex-hook.md)。

## 连接数据源

### CPA 多账号额度

设置 → 数据源 → **CPA 管理额度**，填写完整管理地址和管理密钥：

- 新版默认 `http://127.0.0.1:8317/v8/management`；旧版分支可显式填写 `/v0/management`，不静默回退。
- 远程必须HTTPS，本机回环可HTTP。只查询启用的 Codex 账号，不下载凭据；仅在点选并确认使用重置卡后，才尝试重置该账号的额度。
- 密钥只保留当前会话，也可配置 `CPA_MANAGEMENT_KEY`，按进程→Windows用户→系统环境变量读取。
- 额度同步 **5–3600秒**，默认60秒；未完成的上一轮查询不重叠。
- 账号列表默认显示最早到期的三张重置卡，悬停展开至多十张，并可查看每张卡的剩余时间和到期时刻。单账号小窗只显示不可点击的标记。两处均按剩余时间着色：至少 7 天为绿，超过 3 天但不足 7 天为橙，3 天内为红，时间未知为灰。
- CPA 标记不可用的账号在详情和悬停小窗显示 0% 可用额度，不计入总体水位。CPA 提供重试时间时显示倒计时；账号列表仍可使用查到的重置卡，详见[数据源配置](docs/configuration.md)。
- CPA 报告模型冻结时，可在账号行查看受影响模型，并手动解除该账号的 CPA 调度冷却。这个操作不消耗重置卡，也不恢复上游额度。
- 账号列表支持按 CPA 路由优先级排序；开启后移动账号会写回 CPA，悬停账号也可用行首数字旁的上下箭头单独调整。

不同CPA版本接口可能不同，详细配置和排错见 [数据源配置](docs/configuration.md)。

### 本地 Codex 额度

设置 → 数据源 → **本地 Codex 认证（ChatGPT登录）**。路径留空优先复用原生Codex CLI当前登录（文件或keyring认证）；无CLI时尝试默认auth.json。也可手动选择认证文件只读查询。

只显示当前账号额度，不与CPA混合。API Key登录没有订阅额度。本工具不复制或保存OAuth令牌、不创建推理请求；CLI自行维护认证缓存。文件直连使用内部额度接口，可能受上游更新影响，优先使用CLI方式。

未启用Keeper时，**本地认证默认读取本机session的Token计量**：每秒增量只读`CODEX_HOME/sessions`，未设置时使用用户目录`.codex/sessions`。现有会话每秒更新，新活跃会话最多5秒发现；大日志初次只读尾部4MiB时需最多60秒建立完整窗口。手动选择auth.json不改变session目录。显式启用Keeper仍使用Keeper，不在来源间静默回退。

显示最近60秒计量增量及其平均tk/s，输入缓存已包含在输入、推理已包含在输出，不重复相加。统计本机所有会话（含CLI与并行会话），不能按当前认证账号隔离，不包含其他设备或云端未落盘记录；不是逐Token生成速度。仅提取时间和用量数字，不保存或上传会话正文；日志格式变化或权限不足时明确报错。

### CPA Usage Keeper 流量

勾选 **使用 CPA Usage Keeper 查询Token统计**，填写独立部署的 [CPA Usage Keeper](https://github.com/Willxup/cpa-usage-keeper) **应用根地址**和其登录密码。

例如 `https://stats.example.com/` 或 `https://stats.example.com/keeper/`。它不是CPA管理地址或Keeper插件菜单地址；只安装插件不等于已部署Keeper服务。

Keeper与额度来源独立，可搭配CPA或本地额度。密码仅会话保存，也可由 `KEEPER_LOGIN_PASSWORD` 提供。可信局域网HTTP需明确允许，密码和会话可能明文传输。浮窗每5秒只读查询Keeper事件，**不消费CPA队列**。兼容旧版CPA用量接口及同源自定义快照，见 [数据源配置](docs/configuration.md)。

## 指标口径与安全

Windows 唤醒、解锁、RDP 重连或显示布局切换后，浮窗会等桌面稳定再重新定位。客户端窗口探测在后台运行，不阻塞鼠标和菜单；唤醒与重连后保留上次额度，直到新数据到达。

- 水位是有效账号**剩余百分比的等权平均**，不是 Token 绝对总额度。CPA 单账号请求超时或收到 HTTP 502、503、504 时，沿用最后一次成功额度，最多保留各窗口的 3 个周期；悬停账号旁的标记可查看原因和取样时间。无可用数据时显示“—”。
- **m 水位**使用上游实际返回的30天月窗口，不折算成5h或7天。Free账号缺少月窗口时保留m并显示未知；悬停可查看剩余百分比及已知的重置时刻。
- 橙色线：`clamp(1 - (周重置时间 - 当前时间) / 7天, 0, 1)`，表示时间进度，不是已用额度。
- **均 tk/s = 最近60秒已完成请求Token总量 ÷ 60秒**，不是正在生成的输出速度。长请求完成前、Keeper采集延迟和服务缓存会影响显示。
- 流量按CPA/Keeper全局口径统计，不一定只来自列表账号。无完成记录显示“—”并说明；错误或过期不沿用旧速率。
- 本地认证默认使用本地session流量，Keeper显式启用时优先；本地session是计量记录增量，CPA/Keeper是已完成请求口径，二者不混算。
- 不跳过TLS验证、不跟随HTTP重定向，不跨源转发CPA管理密钥。

## 构建与发布

需要Windows及 [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)，建议PowerShell 7。在仓库根目录执行：

```powershell
dotnet run --project "tests/QuotaFloat.Tests/QuotaFloat.Tests.csproj" -c Release
& "scripts/build-local.ps1"
& "release/CodexQuotaFloat.exe" --demo
& "scripts/publish-release.ps1" -Version "1.6.2"
```

普通Build后完整输出自动复制到 `release/`。本地构建脚本只结束本项目占用文件的测试程序，构建与哈希校验成功后重启；失败不启动不完整版本。发布打包用独立暂存目录，不覆盖本地测试程序。

生成安装包、两个 ZIP、SHA256 清单和发布说明，位于 `artifacts/github-release/1.6.2/`。自包含发布不裁剪 WPF 运行时，不是单文件 EXE。标签推送在校验与上传成功后自动发布 GitHub Release（正式版设为 Latest，预发布版不设）；手动运行仅生成 Actions 产物，详见 [发布流程](docs/publishing.md)。

## 测试与截图

```powershell
& "release/CodexQuotaFloat.exe" --render-preview "artifacts"
Start-Process -FilePath "release/CodexQuotaFloat.exe" -ArgumentList '--smoke-test "artifacts/native"' -WindowStyle Hidden -Wait
& "scripts/update-screenshots.ps1"
```

离线预览不读取用户设置、不连接CPA，截图仅用匿名数据。原生冒烟创建实际窗口，不操作系统鼠标或保存配置；检查日志保存在指定输出目录。自动检查不替代真实认证联调和物理鼠标验收；CI执行逻辑及离线WPF检查，多屏原生检查需本地交互式桌面。

设置位于 `%LOCALAPPDATA%/CodexQuotaFloat/settings.json`，含界面选项、服务地址、可选认证路径和排序账号ID，不含密码、OAuth令牌或额度快照。分享日志前检查账号标识、地址和本机路径，不提交auth.json、.env或真实配置。

本项目不是OpenAI官方产品，与CPA和Keeper独立维护。

边框橙色环表示总体重置周期已走过时间，从顶部顺时针前进。普通账号按7天、仅月窗口按实际月周期，已知且无错误的账号等权平均；未知或旧快照不绘制进度，到期保持100%。顶部悬停显示百分比，内部水位仍表示剩余额度。
## 关于、安装与更新

右键浮窗或托盘 → **关于与更新**，查看实际程序版本及 GitHub 地址。启动时只检查正式版；点击「下载并安装」立即下载，不再弹确认框。关闭关于窗口可取消下载；安装包校验通过后打开安装向导，不静默安装。

新增 `CodexQuotaFloat-<版本>-win-x64-setup.exe`：包含.NET10，默认安装到当前用户的`%LOCALAPPDATA%/Programs/CodexQuotaFloat`，无需管理员权限，支持开始菜单、可选桌面快捷方式、覆盖升级和卸载。设置仍在原位置，卸载不删除设置；便携包继续提供。便携版更新会迁移到安装版，旧目录不会自动删除；启用跟随时新路径需要重新审核Codex Hook。

检查更新和下载遵循 Windows 系统代理设置。安装包达到 8 MiB 且服务支持分段时用 4 路并行，否则用单连接。下载进度显示大小、速率和连接模式。自动更新只接受本仓库正式 Release 中命名匹配的安装包，限定 HTTPS 和 GitHub 下载主机，最终通过 SHA256 校验才运行。SHA256 验证文件完整性，不等同于数字签名；安装包未签名。打开向导后仍可取消；实际覆盖安装失败不保证自动事务回滚，请保留旧安装包。
