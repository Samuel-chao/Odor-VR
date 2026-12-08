#include <Arduino.h>
#include <cstring>
#include "config.h"
#include "pump_control.h"
#include "web_control.h"

namespace {
using namespace OdorConfig;

bool controlReady = false;
uint32_t heartbeatAt = 0;
char line[kLineCapacity];
size_t lineLength = 0;
bool discardingLine = false;
uint32_t lastByteAt = 0;

void printState(const char* prefix, const PumpState& state) {
  Serial.printf("%s PUMP=%s GPIO%u=%s MODE=%s UPTIME_MS=%lu DUTY_PERCENT=%u TARGET_DUTY=%u "
                "PWM_HZ=%lu PWM_TICKS=%lu PWM_READY=%u STATE_SINCE_MS=%lu\n",
                prefix,
                state.high ? "ON" : "OFF", kPumpPin, pumpLevelName(state),
                pumpModeName(state.mode), static_cast<unsigned long>(state.capturedMs),
                state.dutyPercent, state.targetDutyPercent,
                static_cast<unsigned long>(kPwmFrequencyHz),
                static_cast<unsigned long>(state.pwmTicks), state.pwmReady ? 1 : 0,
                static_cast<unsigned long>(state.sinceMs));
}

void printState(const char* prefix) {
  printState(prefix, getPumpState());
}

void rejectLine(const char* reason) {
  // Invalid input cancels any operation and leaves the logical output OFF.
  executePumpCommand("PUMP_OFF");
  Serial.printf("ERR %s PUMP=OFF GPIO%u=LOW MODE=IDLE\n", reason, kPumpPin);
}

void printInfo() {
  Serial.printf(
      "INFO fw=%s chip=%s cores=%u cpu_mhz=%u flash_bytes=%lu uptime_ms=%lu\n",
      kFirmwareVersion, ESP.getChipModel(),
      static_cast<unsigned int>(ESP.getChipCores()),
      static_cast<unsigned int>(ESP.getCpuFreqMHz()),
      static_cast<unsigned long>(ESP.getFlashChipSize()),
      static_cast<unsigned long>(millis()));
}

void printControlEvents() {
  PumpEvent event;
  while (takePumpEvent(event)) printState(event.name, event.state);
}

void handleCommand(const char* command) {
  if (std::strcmp(command, "PUMP_OFF") == 0) {
    executePumpCommand("PUMP_OFF");
    printState("ACK PUMP_OFF");
  } else if (std::strcmp(command, "STATUS") == 0) {
    printState("STATUS");
  } else if (std::strcmp(command, "PING") == 0) {
    Serial.println("PONG");
  } else if (std::strcmp(command, "INFO") == 0) {
    printInfo();
  } else if (std::strcmp(command, "NETWORK") == 0) {
    printNetworkInfo();
  } else if (std::strcmp(command, "HELP") == 0) {
    Serial.println("HELP PUMP_ON PUMP_OFF PWM STATUS TEST PING INFO HELP NETWORK");
    Serial.printf("PWM_USAGE PWM <0..100> MAX_ON_MS=%lu\n",
                  static_cast<unsigned long>(kMaxOnMs));
  } else if (std::strncmp(command, "PWM ", 4) == 0 || std::strcmp(command, "PWM") == 0) {
    const char* value = command + 3;
    if (*value != ' ' || !value[1]) { rejectLine("INVALID_DUTY"); return; }
    ++value;
    int duty = 0;
    for (; *value; ++value) {
      if (*value < '0' || *value > '9') { rejectLine("INVALID_DUTY"); return; }
      duty = duty * 10 + (*value - '0');
      if (duty > 100) { rejectLine("INVALID_DUTY"); return; }
    }
    const PumpResult result = executePumpCommand("PWM", false, 0, duty);
    if (result == PumpResult::Busy) Serial.println("ERR BUSY");
    else if (result == PumpResult::Fault) printState("ERR PWM_FAULT");
    else printState("ACK PWM");
  } else if (std::strcmp(command, "PUMP_ON") == 0 ||
             std::strcmp(command, "TEST") == 0) {
    const PumpResult result = executePumpCommand(command);
    if (result == PumpResult::Busy) {
      // Repeated ON never extends the current limited output interval.
      Serial.println("ERR BUSY");
      return;
    }
    if (result == PumpResult::Fault) { printState("ERR PWM_FAULT"); return; }
    if (std::strcmp(command, "PUMP_ON") == 0) {
      printState("ACK PUMP_ON");
    } else {
      printState("ACK TEST");
    }
  } else {
    rejectLine("UNKNOWN_COMMAND");
  }
}

void receiveCommands() {
  for (size_t count = 0; count < kBytesPerLoop && Serial.available(); ++count) {
    printControlEvents();
    const char c = static_cast<char>(Serial.read());
    lastByteAt = millis();
    if (c == '\n' || c == '\r') {
      if (!discardingLine && lineLength > 0) {
        line[lineLength] = '\0';
        handleCommand(line);
      }
      lineLength = 0;
      discardingLine = false;
    } else if (!discardingLine) {
      if (c < 32 || c > 126) {
        rejectLine("INVALID_CHARACTER");
        discardingLine = true;
        lineLength = 0;
      } else if (lineLength >= kLineCapacity - 1) {
        rejectLine("LINE_TOO_LONG");
        discardingLine = true;
        lineLength = 0;
      } else {
        line[lineLength++] = c;
      }
    }
  }
  if ((lineLength > 0 || discardingLine) &&
      millis() - lastByteAt >= kLineTimeoutMs) {
    // A new line delimiter is required after a broken frame or timeout.
    // Keep discarding so delayed command tails cannot become new commands.
    if (!discardingLine) {
      rejectLine("INCOMPLETE_LINE");
      lineLength = 0;
      discardingLine = true;
    }
  }
}
}  // namespace

void setup() {
  controlReady = beginPumpControl();
  Serial.begin(kSerialBaud);
  delay(kStartupDelayMs);
  if (!controlReady) {
    Serial.printf("FATAL CONTROL_INIT_FAILED GPIO%u=LOW\n", kPumpPin);
    return;
  }
  Serial.printf("ODOR_ESP32_READY VERSION=%s PROTOCOL=%u\n",
                kFirmwareVersion, kProtocolVersion);
  Serial.println("NOTICE PROTOTYPE_TEST CONFIRM_WIRING_AND_POWER_BEFORE_ACTIVATION");
  Serial.printf("LIMIT MAX_ON_MS=%lu TEST_OFF_MS=%lu TEST_ON_MS=%lu\n",
                static_cast<unsigned long>(kMaxOnMs),
                static_cast<unsigned long>(kTestOffMs),
                static_cast<unsigned long>(kMaxOnMs));
  Serial.printf("PWM_CONFIG FREQUENCY_HZ=%lu RESOLUTION_BITS=%u DUTY_DEFAULT=0\n",
                static_cast<unsigned long>(kPwmFrequencyHz), kPwmResolutionBits);
  printInfo();
  printState("STATUS");
  if (!beginWebControl()) {
    executePumpCommand("PUMP_OFF");
    Serial.printf("ERR WEB_START_FAILED GPIO%u=LOW SERIAL_AVAILABLE\n", kPumpPin);
  }
}

void loop() {
  if (!controlReady) { delay(100); return; }
  printControlEvents();
  receiveCommands();
  printControlEvents();
  const uint32_t now = millis();
  if (now - heartbeatAt >= kHeartbeatMs) {
    heartbeatAt = now;
    printState("HEARTBEAT");
  }
  delay(1);
}
