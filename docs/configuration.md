# 数据源配置与排错

Codex Hook 关联启动不属于数据源配置；开启、信任、首次消息触发及排错见 [Hook 关联启动图文指南](codex-hook.md)。

## CPA额度

新版管理根地址例：`https://cpa.example.com/v8/management`；本机默认 `http://127.0.0.1:8317/v8/management`。旧版支持显式 `/v0/management`，不自动探测回退。

新版通过 `GET /credentials` 筛选启用Codex账号，管理代理 `POST /requests/api-call` 查询上游usage；旧版使用 `/auth-files`、`/api-call`。按窗口秒数识别5h/周，将已使用比例转为剩余比例。并发最多3个，每个请求12秒超时；大量账号不建议5秒轮询。

密钥可在设置输入或使用 `CPA_MANAGEMENT_KEY`。读取进程→Windows用户→系统环境变量。双击缺少密钥时检查是否写入Windows用户变量，而非仅某个PowerShell进程。不要在问题报告中粘贴密钥。

- 401/403：核对CPA管理密钥及管理接口权限，修正后F5。
- 404：核对版本、根路径与反向代理转发，不能把网页URL当作管理API根地址。
- 某账号失败：标记状态，不以演示或满额替代。

仅当单账号的额度请求超时时，才沿用本机缓存的最后一次成功数据。5h 窗口最多保留 15 小时，周窗口最多 21 天，月窗口按实际周期计（30 天窗口为 90 天）。分别从最后一次成功取样起算；超时不会延长保留期限。仍有效的旧值参与水位，详情明确标注取样时间，旧重置时间不参与总体重置进度。缓存保存在设置目录的 `quota-cache.json`，仅保存 CPA 来源、账号索引、额度和时间，不含凭据。

依据：[CPA管理接口](https://help.router-for.me/management/apiv8)。

### CPA 全局 Fast

使用 CPA v8 额度来源且配置管理密钥后，在**浮窗右键菜单 → 开启 CPA 全局 Fast**直接开启，再从同一菜单关闭。开启后，所有经过同一台 CPA 且匹配 `codex` 协议、`gpt-*` 模型的请求都会被设置为 `service_tier: priority`，不区分账号或客户端。实际档位由上游决定，可能更快消耗额度或积分。

浮窗在启动、额度定时同步或按 F5 时读取服务器状态。确认全局规则后，水柱显示带闪电的 **FAST** 徽标，不改变液体颜色、液面或额度百分比。服务器已有的规则也会显示（部分匹配显示 **F·部分**）；关闭只移除浮窗自己创建的规则，不移除管理员配置。若有档位冲突，先到 CPA 检查规则。切换时请勿同时在管理面板编辑同一覆盖列表：CPA v8 按整个列表替换，没有公开的条件写入接口。

## 本地认证

路径留空优先使用PATH中的原生 `codex.exe app-server`，其次查找Windows Codex应用CLI位置。只执行初始化、`account/read` 和 `account/rateLimits/read`，不启动推理；CLI自行维护认证缓存。不执行codex.cmd等shell脚本。

无CLI时尝试 `CODEX_HOME/auth.json` 或 `%USERPROFILE%/.codex/auth.json`。手动路径只读文件，不复制、刷新或改写令牌。API Key模式没有订阅限额，必须是ChatGPT账号登录。换号后刷新；认证过期应在Codex更新登录。本地只显示一个账号额度。

- 桌面客户端能显示额度，不代表默认CLI或所选文件使用同一份ChatGPT登录。提示API Key时，应选择实际的ChatGPT `auth.json`，不要把API Key转换或伪装成OAuth令牌；不要覆盖正在使用的CPA认证。
- 文件模式兼容UTF8（有/无BOM）及带BOM的UTF16。认证文件解析失败、额度接口返回网页/无效JSON、CLI协议失败分别提示；不会输出文件、令牌或响应正文。
- 官方支持文件、系统凭据库及仅进程内认证。凭据库或进程内认证不一定有可用的 `auth.json`；本工具不会读取桌面客户端进程内存或导出系统凭据。路径留空的CLI模式仍须使用有效ChatGPT登录。
- 月周期独立计入m水位，仅月账号只显示m，混合账号最多5h/7d/m；不折算成5h/周。Free缺少实际月窗口时m保持“—”，不伪造百分比。其他非标准周期仅显示详情。
- 本地CLI及文件模式最多等待30秒；CLI超时会标明启动、账号读取或额度读取阶段。文件模式连接超时检查网络/代理；CPA查询超时不受本地设置影响。失败保留旧快照并标记，旧值不是当前额度。

依据：[Codex认证](https://developers.openai.com/codex/auth/)、[App Server](https://developers.openai.com/codex/app-server/)。

### 本地session流量（本地认证默认）

未勾选Keeper时，读取`CODEX_HOME/sessions`，默认`%USERPROFILE%/.codex/sessions`，不依赖auth.json内容、不读取会话正文之外的凭据。手选认证文件不会改变session目录。只保留`token_count`的时间和用量数字，不上传日志。

现有文件每秒在后台增量读取；每5秒发现新增或重新活跃的会话。累计用量差值去重，首条或累计重置时使用last计量；输入已含缓存、输出已含推理，不重复累计。最近60秒增量÷60秒为浮窗平均tk/s，不是逐Token输出速度；session未写入新计量时不会捏造活动。

统计本机全部会话，无法按当前账号隔离；不覆盖其他设备或未落盘的云端会话。日志格式依据本机观察，不是稳定公开接口契约。初次大文件仅读取尾部4MiB，最多预热60秒才显示完整窗口；增量超限或格式/权限异常明确提示，不用部分数据冒充完整统计。没有目录/最近无计量/读取失败分别显示说明。显式勾选Keeper时继续使用Keeper，不静默混合或回退。

## Keeper

独立部署 [CPA Usage Keeper](https://github.com/Willxup/cpa-usage-keeper)，确认浏览器能打开其应用首页，再把**应用根URL**填写到Keeper地址，例如 `https://stats.example.com/keeper/`。不要填写CPA管理根路径、插件菜单路径或 `/api/v1/...`。

程序查询 `GET /api/v1/auth/session`，必要时以Keeper密码调用 `POST /api/v1/auth/login`，随后每5秒只读查询 `/api/v1/usage/events?range=5h&page_size=100&cursor_mode=true`。一轮查询可能分页；显示只统计最近60秒。事件ID去重，只使用时间和Token统计，不读取请求正文。界面仍每秒更新，F5可立即取数。

密码可用 `KEEPER_LOGIN_PASSWORD`（进程→用户→系统）；不复用CPA密钥、不落盘。默认HTTPS，本机HTTP允许，私有IP的HTTP需手动勾选允许局域网HTTP；公网HTTP、URL内嵌凭据、重定向及跳过证书验证均不支持。

- 400：检查Keeper版本及事件查询接口是否支持range=5h和游标分页。
- 401/403：检查Keeper自己的密码；修正后保存或F5。
- 404：检查应用根URL、部署子路径与代理配置，而非不断更换密码。
- 近期无记录：平均流量显示“—”，不是数据接入失败；悬停看截至时间及提示。
- 流量滞后：只统计已完成请求，受Keeper采集延迟及时间偏差影响，不能据此判断正在生成的速度。

401/403/404会暂停自动查询；整轮4秒超时，分页或返回超限不使用部分数据冒充完整统计。本工具不控制Keeper的采集方式，部署者仍应确认Keeper不会回退消费CPA队列。

## 同源只读快照

旧版CPA分支仍有 `GET /usage` 时可留空快照地址；新版v8未配置只读快照显示流量未接入。也可提供**与CPA同域名、同端口**的只读统计快照URL，由反向代理提供，不跨源转发密钥。

绝不访问 `/usage-queue` 或 `/observability/usage/queue` 等读取后删除记录的接口，不回退消费队列，不创建或改写统计服务。

快照至少包含最近60秒已完成请求，可返回数组或：

```json
{"records":[{"request_id":"unique-id","timestamp":"2026-10-12T12:00:00+08:00","tokens":{"total_tokens":1234}}]}
```

稳定唯一请求ID可可靠去重，无ID则兼容摘要与出现次数；服务需足够及时，服务缓存5秒时每秒轮询也不能取得逐秒原始事件。仅内存保留必要统计，不保存密钥、邮箱、输入或响应正文。
