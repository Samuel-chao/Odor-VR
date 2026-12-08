# ESP32 气泵控制

本工程使用 PlatformIO 和 Arduino。当前固件为 **0.4.5**。正式头显串口测试使用经典 ESP32 的 `esp32dev` 环境，气泵控制信号是 GPIO13，串口为 115200 baud。固件对实际正值输出采用独立的 4 秒上限。

在首次构建前，用 PlatformIO 环境的 Python 执行 `ESP32/tools/setup_wifi.py`，在本机创建 Wi-Fi 配置。参考 [wifi_secrets.example.h](include/wifi_secrets.example.h)。构建时会由 [pio_prepare.py](tools/pio_prepare.py) 嵌入 [控制网页](web/index.html)。

确认外接气泵 5 V 供电已断开后，可在仓库根目录构建经典 ESP32 固件。

```powershell
pio run --project-dir ESP32 --environment esp32dev
```

烧录时应按实际设备确认串口和接线。其他环境、引脚和版本参数见 [platformio.ini](platformio.ini) 与 [config.h](include/config.h)。
