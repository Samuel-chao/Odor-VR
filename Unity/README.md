# Odor Unity 原型

## VIVE 头显预览

坐好面向正前方，在 Focus Vision 内打开 VIVE Business Streaming，确认 SteamVR 识别头显，然后双击 `Builds/M4-Headset/GreenhouseVR.exe`。温室使用 OpenXR 从头显取得头部姿态，启动时的坐姿作为相对站点机位的参考。植物评分时，拨动任一手柄的摇杆选分。首次拨动选中 **3**，随后每次回中再往左或右拨动一格，用食指扳机确认。电脑键盘 **1–5** 选分和**空格**确认也可用。预览的气味指令写入模拟日志。

程序在 OpenXR 报告已追踪的头显后开始会话。未检测到头显或追踪持续中断会提示并结束。通过头显后，可在 `Builds/M4-Headset/Logs` 核对 `desktopSimEffective: false`、头显名称及会话状态。

Unity 菜单 `Tools > Odor Study > Build Headset Preview` 可生成单独的 Windows OpenXR 包。批处理入口是 `OdorStudy.Editor.BuildHeadsetPreview.Build`。头显评分直接读取 Unity Input System 中的 Focus 3 或 Cosmos 控件，其他兼容的 OpenXR 控制器可通过 XR 输入使用评分。摇杆选分和扳机确认各写一条 `RATING_INPUT` 日志。眼动与 90 FPS 目标需单独验收。

2026-12-06，Focus Vision 通过 VIVE Business Streaming 使用 Cosmos 映射。调整评分输入读取后，头显短版日志记录了摇杆左右拨动及扳机确认，完成门边两张评分卡。复测日志位于项目根目录 `work/m4/vive-input-retest-20261206-203005/`。

同日，以 Focus Vision 完成一轮实机短版。门铃、蓝钥匙和花盆按站点顺序播放。日志记录 22 次摇杆选分输入、6 次扳机确认和 6 条评分。蓝钥匙产生唯一一条模拟气味记录，会话到达出口并记录为 `completed`。全流程验证见项目根目录 `work/m4/vive-full-flow-20261206-203423/full-flow-verification.json`。

头显真实串口联测使用独立包 `Builds/M4-Headset-Serial/GreenhouseVR.exe`，重建入口为 `OdorStudy.Editor.BuildHeadsetPreview.BuildSerialDryRun`。从 Unity 目录运行 `& .\Builds\M4-Headset-Serial\GreenhouseVR.exe -odorSerialDryRun COM5`。根据当前串口预检替换 COM5。程序等待头显可追踪、串口握手和设备空闲后进入 A 版。只有蓝钥匙事件发送一次 `PWM 50`，结束后核对设备归零。该包默认用于空载联测，带泵测试按现场供电及气路条件单次执行。常规 M4 头显预览使用模拟输出。

2026-12-06，重建 GPIO13 实机串口头显包并完成一次洁净空气短版联测。三个事件和六次手柄评分全部完成。蓝钥匙动画后 20.3 ms 发出唯一一次 `PWM 50`，ESP32 在 4.000 秒后自动归零，约 55 秒后的回查仍是同一次关断状态。用户现场确认泵起转、管口有气流且自行停下。记录位于项目根目录 `work/m4/full-pilot-qa-20261206-203913/`。

## 桌面提取任务

双击 `Builds/Retrieval/Retrieval.exe`。主试输入 `P001` 到 `P012` 的有效编号，从编码表核对匿名瓶码，继续到英文任务说明。被试点击开始后，先听左右耳之一的短提示音，约 1.5 秒后看到左侧或右侧的黄色星形。按 **F** 判断同侧，按 **J** 判断异侧。想法自发浮现时可按 **空格**，填写关键词、清晰度、具体性和自发或刻意回想，提交后继续。

标准排程包含 300 个约 4 秒的试次，共 20 分钟任务有效时间。声音与图标的四种左右组合各 75 次。左右和脉冲间隔按编号固定种子随机，首次脉冲安排在任务有效时间 120 秒。六次脉冲之间间隔 120–180 秒。填报告时任务时钟暂停，已经开始的脉冲继续由串口线程计时。两耳持续播放低电平粉红噪声，500 Hz 的 0.5 秒提示音只送入指定声道。耳机左右声道、实际响度及掩蔽效果需在实验设备上核对。

点击开始后，程序通过 COM5 核对 ESP32 0.4.5 固件和 GPIO13 空闲状态。串口号如有变化，可以用 `-retrievalPort COM编号` 指定。到指定试次的提示音时刻，Unity 发送 `PWM 50`，根据设备应答安排 `PUMP_OFF`，并核对设备实际记录的起止间隔以及最终空闲状态。脉冲目标为 3 秒，程序接受设备计时在目标的 ±100 毫秒内。连接失败或时长异常时终止会话。固件保留独立的 4 秒截止。程序只使用匿名瓶码，管口气流和气味抵达时间需在台架测量。

- `schedule.csv` 保存事先生成的全部试次与脉冲安排。
- `trials.csv` 保存左右位置、提示音目标时间、星形呈现、反应及正确性。
- `reports.csv` 保存按空格和提交的时间及四项回答。
- `pulses.csv` 记录提示音目标时刻、串口启停应答时间、设备起止时间戳、实际输出间隔和确认状态。
- `serial.csv` 分行记录串口发送、应答及故障。 `events.csv` 同时记录单调时钟、UTC 与任务有效时钟。
- `session.json` 记录匿名编号与瓶码、随机种子、时序、端口、固件版本和完成状态。日志默认位于包目录的 `Logs`。

Unity 菜单 `Tools > Odor Study > Build Desktop Retrieval` 可重建。批处理入口为 `OdorStudy.Editor.BuildDesktopRetrieval.Build`。

2026-12-03 已验证标准 300 试次排程，并在 Windows 播放器完成缩短的 16 试次验收。测试核对了 F/J、单次报告、暂停前后任务时钟和三次虚拟脉冲。Direct3D 11 播放器实拍截图及短流程日志位于项目根目录 `work/retrieval/`。

2026-12-06 已完成正式 300 试次的自动验收，任务有效时间为 20 分钟，从任务开始到结束 1203.41 秒。四种左右组合各 75 次，程序完成了 F/J 判断、一条测试报告、报告期间的时钟暂停与恢复，以及六次与提示音排程对齐的 3 秒模拟脉冲。提示音目标时刻至星形出现的日志间隔为 1.5000–1.5111 秒。此轮核对软件排程，耳机实际响度和掩蔽效果仍需实测。验收结果位于 `work/m4/full-pilot-qa-20261206-203913/Retrieval/formal-retrieval-verification.json`。

## M3b 模拟串口预览

双击 `Builds/M3b/OperatorConsole.exe`。输入 Pilot 编号，选择回包情形，再点 **连接预检**。程序用软件回包核对 `PING / PONG` 和大 ESP32（`GPIO25`）的空闲 `STATUS`。编号、日志目录和模拟设备状态均通过后才可开始会话。可以先点 **模拟测试脉冲**，查看应答、运行和自动停止。

回包情形包括正常、连接超时、设备拒绝、应答后断连和脉冲应答超时。进入参与者流程后，设备报错、超时或断连会终止该模拟会话并保留日志。断连状态表示缺少后续回包。

- 主试台连接和试脉冲记录在 `Logs/DevicePreflight/attempt-*.csv`。
- 会话内的 `device.csv` 为每次发出、收到和通信状态变化分别写一行，记录主机时间、方向、请求编号、回包原文及应答延迟。`events.csv` 里关联事件请求、应答、自动停止与故障。
- 模拟器按大 ESP32 固件 0.4.2 的 2 秒上限产生 `EVENT AUTO_OFF`。研究配置的 3 秒请求在会话中单独记录。应答延迟属于模拟接收数据，实际设备及鼻端到达时间属于后续台架验证。

Unity 菜单 `Tools > Odor Study > Build M3b Mock Serial Preview` 可重建，批处理入口为 `OdorStudy.Editor.BuildDesktopM3b.Build`。

2026-12-03 的 Windows 验收覆盖了主试台连接门控、模拟测试脉冲及五种回包情形。整场模拟在暂停时仍记录设备端自动停止，继续后写入六次评分和三条事件注意记录。断连、设备拒绝和两类超时均保留故障日志和中止状态。验收材料位于项目根目录 `work/m3b/`。

## M3c 编码阶段串口空载测试

从 `Unity` 目录执行以下命令。启动前断开气泵的外接 5 V，只保留经典 ESP32 的 USB 连接，用 pyserial 核对 CH340 的当前端口并替换示例中的 `COM5`。

```powershell
& .\Builds\M3c-Serial\Greenhouse.exe -odorSerialDryRun COM5
```

程序通过 `PING`、`INFO`、`HELP` 和 GPIO13 空闲 `STATUS` 核对当前接线的经典 ESP32。程序核对固件声明的 2 秒或 4 秒上限，当前正式构建使用 0.4.5 的 4 秒脉冲。通过预检后进入桌面温室 A 版，蓝钥匙动画触发时只发一次 `PWM 50`。程序接收应答和自动停止回包，再用 `STATUS` 确认输出已关闭。键盘 **1–5** 选分，**空格**确认，鼠标转向事件。头显和主试台可继续使用已有模拟预览。

`device.csv` 分行记录串口指令与回包的主机时间、请求编号及原文。`events.csv` 记录固件实际支持的时长、研究配置的时长、动画开始、串口发送、应答和停止确认。固件 0.4.5 的 `STATE_SINCE_MS` 表示设备状态切换时刻，`UPTIME_MS` 表示回包采样时刻。Unity 用原请求编号把这两项和相关应答、停止事件关联。气流和鼻端气味抵达时间需带载测量。

Unity 菜单 `Tools > Odor Study > Build Serial Dry Run` 可重建，批处理入口为 `OdorStudy.Editor.BuildDesktopSerialDryRun.Build`。

2026-12-04 在气泵外接 5 V 断开的条件下，用桌面自动短版完成固件 0.4.2 的空载验收。COM5 上只发送一次 `PWM 50`。蓝钥匙动画开始至发送为 11.1 ms，发送至收到应答为 14.1 ms。固件回包的运行时间差为 2.000 s，后续 `STATUS` 确认 GPIO25 为 LOW、PWM 计数为 0。三段事件及六次评分均写入日志。现场记录位于项目根目录 `work/m3c/bench-20261204-192934/`。

同日更新至固件 0.4.4，重跑桌面空载短版。预检报告研究配置3000 ms、台架固件4000 ms，三个事件和六次评分完整记录。蓝钥匙事件的单次 `PWM 50` 在固件应答后4000 ms自动停止，`STATUS` 确认已归零。现场记录位于 `work/device-4s/bench-20261204-193749/`。

2026-12-04 晚间以固件 0.4.5 完成桌面短版。蓝钥匙动画开始后25.2 ms发送唯一的 `PWM 50`，15.9 ms后收到应答。设备记录状态起止为88180和92180 ms，间隔4000 ms，最终GPIO25为LOW且PWM计数为0。用户报告气泵仍无声且未转动，带泵联测未通过。现场日志位于 `work/serial-transition-4s/desktop-clean-air-20261204-215403/`。

2026-12-05 用 GPIO13 的正式4秒固件完成桌面自动短版空载联测。气泵外接5 V断开，蓝钥匙动画开始后 33.0 ms发送唯一的 `PWM 50`，16.3 ms后收到应答。同一请求编号关联应答和自动关闭，设备状态时刻从 56432 ms 到 60432 ms，间隔4000 ms。最终 `STATUS` 确认 GPIO13 为 LOW、0%，三段事件和六次评分均已记录。对应的 `events.csv` 和 `device.csv` 位于 `work/d13-four-second/20261205-214700/Logs/M3C-DRYRUN_20261205_084916/`。

同日用同一桌面自动短版完成带泵洁净空气联测。蓝钥匙动画开始后 26.8 ms发送一次 `PWM 50`，发送后 15.2 ms收到设备应答。设备记录4000 ms后自动归零，最终回报GPIO13为LOW、0%。用户确认泵起转、管口有气流并自行停下。对应的 `events.csv` 和 `device.csv` 位于 `work/d13-four-second/loaded-20261205-215132/Logs/M3C-DRYRUN_20261205_085150/`。

此前 GPIO25 版的头显真实串口联测包已生成。共享头显流程在独立 OpenXR 模拟运行时完成六次双手柄评分、三条事件注意记录和一次模拟气味触发。原始模拟记录位于 `work/serial-transition-4s/mock-openxr-controller-e2e/runs/nullgfx-ns_7uetq/`。实体头显与气泵在当时尚未联验，最新结果见本文开头。

## M3a 模拟主试台

双击 `Builds/M3a/OperatorConsole.exe`。输入 `P001` 至 `P012` 中的编号，核对匿名瓶码和 A 版。预检核对编号、参与者程序和日志目录。通过后点击开始，主试台会打开单独的温室窗口。参与者用鼠标转头，按 1–5 选分并按空格确认。

在主试台可以暂停、继续和中止。暂停期间会话计时、动画与评分停在当前进度。继续沿用同一个会话。会话结束后可从主试台打开对应日志，`events.csv` 中的 `OPERATOR_ACTION` 记录操作，`session.json` 记录匿名瓶码、实际模拟模式和结束状态。

### Pilot 分配与盲法

`PilotAllocation.csv` 每三人用一次随机排序的三种瓶码，12 人均为 A 版。主试台和参与者包只携带编码表。组别映射用 Windows 当前用户加密，保存在 `%LOCALAPPDATA%\OdorStudy\M3a\allocation\PilotGroupKey.dpapi`。装瓶负责人可在生成分配的 Windows 账户上使用 PowerShell 7 执行 `tools/OperatorConsole/PilotAllocation.ps1 -Reveal` 查看映射并核对表的校验值。若需要主试盲法，装瓶负责人和主试应使用分开的账户，只把编码包交给主试。

Unity 菜单 `Tools > Odor Study > Build M3a Operator Preview` 可以重建此包，批处理入口是 `OdorStudy.Editor.BuildDesktopM3a.Build`。M3a 为桌面模拟，所有气味指令均为日志记录。

2026-12-03 在 Windows 主试台上验证了编号及日志目录预检，开始会话后可暂停、继续，并在确认后中止。中止日志保留四条操作以及 `SESSION_END aborted`。另用加速测试副本在铃铛播放中暂停，恢复后完成六次评分和三条事件注意记录。对应验收日志位于项目根目录的 `work/m3a/`。

## M2 温室与桌面流程

工程使用 Unity 2022.3.62f3 和 URP 14.0.12。参与者在固定座位上依次进入入口、门边、中间花床、右侧工作台和后门。每个中间站点评两株植物，站点切换时淡出到黑，切换视点后淡入。

M2 采用草坡美术版。三个评分站按相同顺序运行植物 A 评分、道具事件和植物 B 评分。事件使用固定关键帧和空间音源。

| 站点 | 道具事件 | 配对版本 |
| --- | --- | --- |
| 门边 | 黄铜铃往返摆动两轮，响两声 | B |
| 中间花床 | 钴蓝钥匙落进陶盆 | A |
| 右侧工作台 | 三个绿色小花盆翻落后停在地面 | C |

植物 A 评分后等待至少 5 秒，并等待与上一事件开始的间隔达到 90 秒。进入待触发状态后，头部朝向落在事件锚点的 20° 内即可触发。持续偏离 8 秒会自动触发。对于配对事件，触发帧写入一次模拟气味指令。三个事件都在相同的 `odorLeadMs` 后开播，植物 B 评分从动画开始时计时。实际参数从 `Assets/StreamingAssets/ExperimentConfig.json` 读取。当前 M2 的气味输出为桌面模拟。

## 本机运行

双击 `Builds/M2/Greenhouse.exe` 启动。点击游戏窗口后，移动鼠标可以在固定机位转头。评分面板出现时按 1–5 选分，再按空格确认。Esc 释放光标，左键点击窗口重新捕获。植物 A 评分后可把视线移回两株植物之间，花盆落地后可以用鼠标向下看。

从 Unity 运行或重新构建：

1. 在 Unity Hub 中用 Unity 2022.3.62f3 打开正式项目的 `Unity` 目录。
2. 选择 `Tools > Odor Study > Build Greenhouse` 重建场景。场景保存在 `Assets/OdorStudy/Scenes/Greenhouse.unity`，也可直接打开已有场景。
3. 点 Play 启动一场。左右或上下移动鼠标可以原地转头。按数字键 1–5 选择评分，再按空格确认。Esc 释放鼠标，点击 Game 窗口重新捕获。
4. 等到黑底结束提示出现。本次记录写到 `Unity/Logs/<participantId>_<yyyyMMdd_HHmmss>/`。

菜单 `Tools > Odor Study > Build Desktop Prototype` 重新生成温室并输出 `Builds/M2/Greenhouse.exe`。批处理入口为 `OdorStudy.Editor.BuildDesktopM2.Build`。在生成目录中启动程序时，日志默认写到该目录的 `Logs`。

### 桌面验收

参数 `-odorAutoRun` 通过同一套评分流程提交六条模拟评分，保留预设等待时间并在完成后退出。追加 `-odorAutoLookAway` 可验证超时触发。可用 `-odorLogRoot` 指定绝对日志目录。准备独立的 A、B、C 会话后，在 `Unity` 目录执行：

```text
python tools/compare_runs.py "<A 会话目录>" "<B 会话目录>" "<C 会话目录>"
```

## 日志与边界

- `events.csv` 记录状态、评分、淡入淡出、事件待触发、触发、开始与结束，以及配对事件的模拟输出。时间使用 Unity 的单调实时时钟和精确到毫秒的 UTC 时间。
- `gaze.csv` 以 30 Hz 为目标记录相机位置、方向和射线命中。桌面模式的眼动有效标记为 false。
- `event_attention.csv` 每个事件一行，记录触发方式、开始时的角度及开始后第一秒内的最小角度。最小角度不超过 30° 时标记为已注意。
- `ratings.csv` 记录站点、植物、评分和反应时间。
- `session.json` 记录配置副本、构建时 Git HEAD、Unity 版本、实际运行模式和完成状态。CSV 约每秒落盘，正常结束时再落盘。进程若被强制终止，最后一次落盘后的记录可能丢失。
- M2 的 `counterbalance.csv` 包含 P001–P036 的示例分配。M3a 的独立 Pilot 表供模拟主试台查询。

温室使用可重复生成的几何资产和实时软阴影，鸟叫和风扇底音为合成的固定循环。三个道具音效是原创合成的单声道 WAV，源文件实测为 −26.00 LUFS。头显内的声音与 PC 串流帧率留待 M4 验收。生成的构建、运行日志与 Unity 缓存属于本机输出，`Assets`、`Packages`、`ProjectSettings` 和资源 `.meta` 文件属于工程。

## M2 验收记录

2026-12-03，Windows x64 桌面模拟按原定时序完成 A、B、C 三个版本，全程分别为 382.537、382.566、382.557 秒。每个版本均记录五个站点、三个事件、六次评分、三条注意记录及一条模拟气味指令。比较脚本确认三个版本的站点与事件顺序一致。

独立测试副本验证了 8 秒超时触发和 350 ms 气味前导时间，也通过缩短测试配置让最短事件间隔实际生效。Windows 交互复测覆盖了鼠标转头、Esc 释放、左键重新捕获及数字键加空格评分。三个动画的重复采样姿态一致。Unity 导入后解码的三段音效介于 −26.04 与 −25.96 LUFS。

为了在现有门边机位能看到铃铛，铃铛挂在门边评分台的窄铁架上。验收原始日志位于项目根目录的 `work/m2/acceptance-gvvf8ymu/`。

## M1 验收记录

2026-12-02，Windows x64 播放器在 Direct3D 11 下通过 `-odorAutoRun` 自动走完原定时长的版本 A 桌面流程，全程 382.549 秒。五个状态各有一条 `STATE_ENTER`，时间单调递增。记录六次评分、11,423 条头部视线样本（29.862 Hz）和一条位于 S2 的模拟 `PULSE`。`session.json` 结束状态为 `completed`。此轮测试使用静音参数，环境音已另外核对音源配置。

单独留空第一题，20.006 秒后产生一条 `RATING_WARN`，流程继续等待。场景在已有资产的情况下再次生成成功，163 个生成资产的 GUID 全部保持一致。三个事件锚点距固定坐姿视点均约 2.002 m，偏角约 2.862°。

验收摘要位于项目根目录的 `work/unity-m1/acceptance-20261202-222251/summary.json`。当前实现留在工作树，日志中所记录的 Git HEAD 是本地构建时的提交。
