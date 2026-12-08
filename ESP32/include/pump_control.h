#pragma once
#include <Arduino.h>

enum class PumpMode { Idle, Manual, TestBefore, TestOn, TestAfter };
enum class PumpResult { Ok, Busy, Stale, Invalid, Fault, Unknown };

struct PumpState {
  bool high;  // Nonzero output; partial duty is PWM, not a constant HIGH level.
  PumpMode mode;
  uint32_t sinceMs;
  uint32_t capturedMs;
  uint32_t remainingMs;
  uint32_t revision;
  uint8_t dutyPercent;
  uint8_t targetDutyPercent;
  uint32_t pwmTicks;
  uint32_t driverFrequencyHz;
  bool pwmReady;
};

struct PumpEvent {
  const char* name;
  PumpState state;
};

bool beginPumpControl();
PumpResult executePumpCommand(const char* command, bool checkRevision = false,
                              uint32_t expectedRevision = 0, int dutyPercent = 100);
PumpState getPumpState();
const char* pumpModeName(PumpMode mode);
const char* pumpLevelName(const PumpState& state);
bool takePumpEvent(PumpEvent& event);
