#pragma once

#include <Arduino.h>
#include <soc/soc_caps.h>

#ifndef ODOR_SERIAL_BAUD
#error "Set ODOR_SERIAL_BAUD from monitor_speed in platformio.ini"
#endif

#ifndef ODOR_PUMP_PIN
#error "Set ODOR_PUMP_PIN for the selected board in platformio.ini"
#endif

// Classic ESP32 wiring uses GPIO13. C3 GPIO4 is planned until physically checked.
// These are pre-pump test settings, not calibrated experiment parameters.
namespace OdorConfig {
constexpr uint8_t kPumpPin = ODOR_PUMP_PIN;
static_assert(kPumpPin < SOC_GPIO_PIN_COUNT, "Pump GPIO does not exist on this chip");
constexpr uint32_t kSerialBaud = ODOR_SERIAL_BAUD;
constexpr uint32_t kMaxOnMs = 4000;
constexpr uint32_t kTestOffMs = 3000;
constexpr uint32_t kLineTimeoutMs = 1000;
constexpr uint32_t kHeartbeatMs = 2000;
constexpr uint32_t kStartupDelayMs = 300;
constexpr size_t kLineCapacity = 64;
constexpr size_t kBytesPerLoop = 64;
constexpr char kFirmwareVersion[] = "0.4.5";
constexpr uint8_t kProtocolVersion = 1;
constexpr char kApSsid[] = "Odor-ESP32";
constexpr uint8_t kApChannel = 6;
constexpr uint8_t kApMaxClients = 4;
constexpr uint32_t kControlTaskPriority = 6;
constexpr uint8_t kControlTaskCore = SOC_CPU_CORES_NUM > 1 ? 1 : 0;
constexpr uint32_t kHttpTaskPriority = 5;
constexpr size_t kHttpBodyLimit = 128;
// GPIO-only PWM test settings. Pump/driver compatibility is not established.
constexpr uint32_t kPwmFrequencyHz = 1000;
constexpr uint8_t kPwmResolutionBits = 10;
constexpr uint32_t kPwmPeriodTicks = 1UL << kPwmResolutionBits;
}  // namespace OdorConfig
