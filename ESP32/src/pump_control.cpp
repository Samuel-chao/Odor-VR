#include "pump_control.h"
#include "config.h"
#include <cstring>
#include <freertos/FreeRTOS.h>
#include <freertos/queue.h>
#include <freertos/semphr.h>
#include <freertos/task.h>

namespace {
using namespace OdorConfig;
SemaphoreHandle_t stateMutex = nullptr;
QueueHandle_t events = nullptr;
uint8_t outputDutyPercent = 0;
uint8_t targetDutyPercent = 0;
bool pwmReady = false;
PumpMode mode = PumpMode::Idle;
uint32_t sinceMs = 0;
uint32_t revision = 0;

uint32_t phaseDuration() {
  if (mode == PumpMode::Manual || mode == PumpMode::TestOn) return kMaxOnMs;
  if (mode == PumpMode::TestBefore || mode == PumpMode::TestAfter) return kTestOffMs;
  return 0;
}

PumpState snapshot(uint32_t now) {
  const uint32_t duration = phaseDuration();
  const uint32_t elapsed = now - sinceMs;
  return {outputDutyPercent > 0, mode, sinceMs, now,
          duration > elapsed ? duration - elapsed : 0, revision,
          outputDutyPercent, targetDutyPercent,
          pwmReady ? ledcRead(kPumpPin) : 0,
          pwmReady ? ledcReadFreq(kPumpPin) : 0, pwmReady};
}

void forceLow(uint32_t now) {
  // Leave the peripheral only on failure. Normal operation uses LEDC exclusively.
  ledcDetach(kPumpPin);
  pinMode(kPumpPin, OUTPUT);
  digitalWrite(kPumpPin, LOW);
  pwmReady = false;
  outputDutyPercent = 0;
  targetDutyPercent = 0;
  mode = PumpMode::Idle;
  sinceMs = now;
  ++revision;
}

bool changeState(PumpMode next, uint8_t dutyPercent, uint32_t now) {
  const uint32_t ticks = (dutyPercent * kPwmPeriodTicks + 50) / 100;
  // Arduino's all-bits-set duty is converted by its HAL to full-period ON.
  const uint32_t apiDuty = ticks == kPwmPeriodTicks ? kPwmPeriodTicks - 1 : ticks;
  if (!pwmReady || !ledcWrite(kPumpPin, apiDuty)) {
    forceLow(now);
    return dutyPercent == 0;  // STOP still takes the pin back to GPIO LOW.
  }
  // Duty takes effect at a PWM boundary. Do not fault on an immediate readback.
  outputDutyPercent = dutyPercent;
  mode = next;
  sinceMs = now;
  if (next == PumpMode::Idle) targetDutyPercent = 0;
  return true;
}

void controlTask(void*) {
  for (;;) {
    PumpEvent event{};
    xSemaphoreTake(stateMutex, portMAX_DELAY);
    const uint32_t now = millis();
    const uint32_t duration = phaseDuration();
    if (duration && now - sinceMs >= duration) {
      switch (mode) {
        case PumpMode::Manual:
          changeState(PumpMode::Idle, 0, now);
          event.name = "EVENT AUTO_OFF";
          break;
        case PumpMode::TestBefore:
          changeState(PumpMode::TestOn, targetDutyPercent, now);
          event.name = "EVENT TEST_ON";
          break;
        case PumpMode::TestOn:
          changeState(PumpMode::TestAfter, 0, now);
          event.name = "EVENT TEST_OFF";
          break;
        case PumpMode::TestAfter:
          changeState(PumpMode::Idle, 0, now);
          event.name = "EVENT TEST_DONE";
          break;
        case PumpMode::Idle: break;
      }
      if (!pwmReady) event.name = "EVENT PWM_FAULT";
      event.state = snapshot(now);
    }
    xSemaphoreGive(stateMutex);
    // Never block timing or hold the state mutex while sending logs/network data.
    if (event.name) xQueueSend(events, &event, 0);
    vTaskDelay(1);
  }
}
}  // namespace

bool beginPumpControl() {
  pinMode(OdorConfig::kPumpPin, OUTPUT);
  digitalWrite(OdorConfig::kPumpPin, LOW);
  stateMutex = xSemaphoreCreateMutex();
  events = xQueueCreate(12, sizeof(PumpEvent));
  if (!stateMutex || !events) return false;
  pwmReady = ledcAttach(OdorConfig::kPumpPin, OdorConfig::kPwmFrequencyHz,
                         OdorConfig::kPwmResolutionBits);
  if (!pwmReady || !changeState(PumpMode::Idle, 0, millis()) || !pwmReady) {
    forceLow(millis());
    return false;
  }
  if (xTaskCreatePinnedToCore(controlTask, "odor-control", 2048, nullptr,
                            OdorConfig::kControlTaskPriority, nullptr,
                            OdorConfig::kControlTaskCore) != pdPASS) {
    forceLow(millis());
    return false;
  }
  return true;
}

PumpResult executePumpCommand(const char* command, bool checkRevision,
                              uint32_t expectedRevision, int dutyPercent) {
  xSemaphoreTake(stateMutex, portMAX_DELAY);
  PumpResult result = PumpResult::Ok;
  const uint32_t now = millis();
  const bool activation = std::strcmp(command, "PUMP_ON") == 0 ||
                          std::strcmp(command, "PWM") == 0 ||
                          std::strcmp(command, "TEST") == 0;
  if (activation && (dutyPercent < 0 || dutyPercent > 100)) {
    result = PumpResult::Invalid;
  } else if (std::strcmp(command, "PUMP_OFF") == 0 || (activation && dutyPercent == 0)) {
    ++revision;  // Invalidates delayed ON/TEST requests, including an idle STOP.
    changeState(PumpMode::Idle, 0, now);
  } else if (activation) {
    if (!pwmReady) {
      result = PumpResult::Fault;
    } else if (checkRevision && expectedRevision != revision) {
      result = PumpResult::Stale;
    } else if (mode != PumpMode::Idle) {
      result = PumpResult::Busy;
    } else {
      ++revision;
      targetDutyPercent = static_cast<uint8_t>(dutyPercent);
      const bool isTest = std::strcmp(command, "TEST") == 0;
      if (!changeState(isTest ? PumpMode::TestBefore : PumpMode::Manual,
                       isTest ? 0 : targetDutyPercent, now)) result = PumpResult::Fault;
    }
  } else {
    ++revision;
    changeState(PumpMode::Idle, 0, now);
    result = PumpResult::Unknown;
  }
  xSemaphoreGive(stateMutex);
  return result;
}

PumpState getPumpState() {
  xSemaphoreTake(stateMutex, portMAX_DELAY);
  const PumpState state = snapshot(millis());
  xSemaphoreGive(stateMutex);
  return state;
}

const char* pumpModeName(PumpMode value) {
  switch (value) {
    case PumpMode::Idle: return "IDLE";
    case PumpMode::Manual: return "MANUAL";
    case PumpMode::TestBefore: return "TEST_BEFORE";
    case PumpMode::TestOn: return "TEST_ON";
    case PumpMode::TestAfter: return "TEST_AFTER";
  }
  return "IDLE";
}

const char* pumpLevelName(const PumpState& state) {
  if (state.dutyPercent == 0) return "LOW";
  return state.dutyPercent == 100 ? "HIGH" : "PWM";
}

bool takePumpEvent(PumpEvent& event) {
  return xQueueReceive(events, &event, 0) == pdTRUE;
}
