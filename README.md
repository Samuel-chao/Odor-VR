# Odor VR

Odor VR 是一个基于 Unity 和 OpenXR 的温室实验原型。参与者在头显中观察植物、用手柄评分，并依次经历黄铜铃、蓝钥匙和绿色花盆三个事件。蓝钥匙事件通过串口与 ESP32 气泵控制联动。桌面提取任务提供声音方位判断和记忆报告。

## 打开 Unity 项目

用 Unity Hub 打开 `Unity/` 文件夹，选择 Unity **2022.3.62f3**，等待依赖导入。温室场景是 `Assets/OdorStudy/Scenes/Greenhouse.unity`，桌面任务场景是 `Assets/OdorStudy/Retrieval/Retrieval.unity`。

从 Unity 菜单选择 **Tools → Odor Study → Build Headset Serial Dry Run**。Windows 程序会生成到 `Unity/Builds/M4-Headset-Serial/`。启动 SteamVR 并连接 OpenXR 头显后，从仓库根目录运行下面的命令。示例使用 COM5，实际运行时以当前 ESP32 串口为准。

```powershell
& .\Unity\Builds\M4-Headset-Serial\GreenhouseVR.exe -odorSerialDryRun COM5
```

VIVE Focus Vision 通过 VIVE Business Streaming 接入 SteamVR。拨动摇杆选分，以食指扳机确认。真实串口版在进入温室前检查 ESP32 固件、串口和输出状态。

## 桌面提取和气泵

桌面提取任务使用本地的 `Unity/tools/OperatorConsole/PilotAllocation.csv`。独立测试可以在 Windows PowerShell 7 中使用仓库内的 [PilotAllocation.ps1](Unity/tools/OperatorConsole/PilotAllocation.ps1) 生成测试分配。已有实验的分配表和对应密钥应从授权的本地备份恢复。Unity 菜单 **Tools → Odor Study → Build Desktop Retrieval** 会生成 `Unity/Builds/Retrieval/Retrieval.exe`。

[ESP32 固件](ESP32/README.md)提供真实串口联调所需的设备源码。经典 ESP32 使用 GPIO13，当前固件版本为 0.4.5。

发布包、Unity 缓存、实验日志、实际 Pilot 分配表和 Wi-Fi 凭据均在本地管理。这里保留了 Unity 源码、资源、场景、音频、着色器、配置和构建工具。
