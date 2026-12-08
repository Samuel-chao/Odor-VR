#include "web_control.h"
#include "config.h"
#include "pump_control.h"
#include "web_page.h"
#include "wifi_secrets.h"
#include <WiFi.h>
#include <cJSON.h>
#include <cstring>
#include <cmath>
#include <esp_http_server.h>
#include <esp_random.h>

namespace {
using namespace OdorConfig;
httpd_handle_t server = nullptr;
char controlToken[33] = {};

void responseHeaders(httpd_req_t* request) {
  httpd_resp_set_hdr(request, "Cache-Control", "no-store");
  httpd_resp_set_hdr(request, "X-Content-Type-Options", "nosniff");
  httpd_resp_set_hdr(request, "X-Frame-Options", "DENY");
}

bool getHeader(httpd_req_t* request, const char* name, char* value, size_t capacity) {
  const size_t length = httpd_req_get_hdr_value_len(request, name);
  return length > 0 && length < capacity &&
         httpd_req_get_hdr_value_str(request, name, value, capacity) == ESP_OK;
}

bool validHost(httpd_req_t* request) {
  char host[64];
  return getHeader(request, "Host", host, sizeof(host)) &&
         (std::strcmp(host, "192.168.4.1") == 0 ||
          std::strcmp(host, "192.168.4.1:80") == 0);
}

esp_err_t sendState(httpd_req_t* request, bool ok = true, const char* result = "OK",
                    const char* status = "200 OK") {
  const PumpState state = getPumpState();
  char body[1024];
  const int length = snprintf(
      body, sizeof(body),
      "{\"ok\":%s,\"result\":\"%s\",\"firmware\":\"%s\",\"protocol\":%u,"
      "\"pump\":\"%s\",\"gpio\":%u,\"level\":\"%s\",\"mode\":\"%s\","
      "\"uptime_ms\":%lu,\"state_since_ms\":%lu,\"phase_remaining_ms\":%lu,\"revision\":%lu,"
      "\"max_on_ms\":%lu,\"test_off_ms\":%lu,"
      "\"duty_percent\":%u,\"target_duty_percent\":%u,\"pwm_frequency_hz\":%lu,"
      "\"pwm_resolution_bits\":%u,\"pwm_duty_ticks\":%lu,\"pwm_period_ticks\":%lu,"
      "\"pwm_driver_frequency_hz\":%lu,\"pwm_ready\":%s,"
      "\"wifi\":{\"mode\":\"AP\",\"ssid\":\"%s\",\"ip\":\"192.168.4.1\",\"clients\":%u},"
      "\"token\":\"%s\"}",
      ok ? "true" : "false", result, kFirmwareVersion, kProtocolVersion,
      state.high ? "ON" : "OFF", kPumpPin, pumpLevelName(state),
      pumpModeName(state.mode), static_cast<unsigned long>(state.capturedMs),
      static_cast<unsigned long>(state.sinceMs), static_cast<unsigned long>(state.remainingMs),
      static_cast<unsigned long>(state.revision),
      static_cast<unsigned long>(kMaxOnMs), static_cast<unsigned long>(kTestOffMs),
      state.dutyPercent, state.targetDutyPercent, static_cast<unsigned long>(kPwmFrequencyHz),
      kPwmResolutionBits, static_cast<unsigned long>(state.pwmTicks),
      static_cast<unsigned long>(kPwmPeriodTicks),
      static_cast<unsigned long>(state.driverFrequencyHz), state.pwmReady ? "true" : "false",
      kApSsid, WiFi.softAPgetStationNum(), controlToken);
  if (length < 0 || static_cast<size_t>(length) >= sizeof(body)) return ESP_FAIL;
  responseHeaders(request);
  httpd_resp_set_status(request, status);
  httpd_resp_set_type(request, "application/json; charset=utf-8");
  return httpd_resp_send(request, body, length);
}

esp_err_t handlePage(httpd_req_t* request) {
  if (!validHost(request)) return httpd_resp_send_err(request, HTTPD_400_BAD_REQUEST, "Bad host");
  responseHeaders(request);
  httpd_resp_set_hdr(request, "Content-Security-Policy",
      "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; "
      "connect-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'; form-action 'none'");
  httpd_resp_set_type(request, "text/html; charset=utf-8");
  return httpd_resp_send(request, kWebPage, kWebPageLength);
}

esp_err_t handleStatus(httpd_req_t* request) {
  if (!validHost(request)) return httpd_resp_send_err(request, HTTPD_400_BAD_REQUEST, "Bad host");
  return sendState(request);
}

esp_err_t handleCommand(httpd_req_t* request) {
  char token[48];
  char origin[80];
  if (!validHost(request) ||
      !getHeader(request, "X-Control-Token", token, sizeof(token)) ||
      std::strcmp(token, controlToken) != 0) {
    // Never include the boot token in an unauthorized response.
    httpd_resp_set_status(request, "403 Forbidden");
    httpd_resp_set_type(request, "application/json");
    responseHeaders(request);
    return httpd_resp_sendstr(request, "{\"ok\":false,\"result\":\"FORBIDDEN\"}");
  }
  if (httpd_req_get_hdr_value_len(request, "Origin") > 0 &&
      (!getHeader(request, "Origin", origin, sizeof(origin)) ||
       (std::strcmp(origin, "http://192.168.4.1") != 0 &&
        std::strcmp(origin, "http://192.168.4.1:80") != 0))) {
    httpd_resp_set_status(request, "403 Forbidden");
    httpd_resp_set_type(request, "application/json");
    responseHeaders(request);
    return httpd_resp_sendstr(request, "{\"ok\":false,\"result\":\"BAD_ORIGIN\"}");
  }
  char contentType[64];
  if (!getHeader(request, "Content-Type", contentType, sizeof(contentType)) ||
      (std::strcmp(contentType, "application/json") != 0 &&
       std::strcmp(contentType, "application/json; charset=utf-8") != 0) ||
      request->content_len == 0 || request->content_len > kHttpBodyLimit) {
    return sendState(request, false, "BAD_REQUEST", "400 Bad Request");
  }
  char body[kHttpBodyLimit + 1];
  size_t received = 0;
  const uint32_t started = millis();
  while (received < request->content_len) {
    const int count = httpd_req_recv(request, body + received, request->content_len - received);
    if (count <= 0 || millis() - started >= 1000) {
      sendState(request, false, "REQUEST_TIMEOUT", "408 Request Timeout");
      return ESP_FAIL;  // Close this incomplete request; timing task remains independent.
    }
    received += static_cast<size_t>(count);
  }
  body[received] = '\0';
  // This fixed-command API needs no JSON escapes. Reject embedded NULs/escapes
  // before cJSON decoding so an ON prefix cannot hide a truncated command tail.
  if (std::memchr(body, '\0', received) || std::memchr(body, '\\', received)) {
    return sendState(request, false, "BAD_JSON", "400 Bad Request");
  }
  cJSON* json = cJSON_ParseWithOpts(body, nullptr, true);
  const cJSON* command = json ? cJSON_GetObjectItemCaseSensitive(json, "command") : nullptr;
  const cJSON* requestedRevision = json ? cJSON_GetObjectItemCaseSensitive(json, "revision") : nullptr;
  const cJSON* requestedDuty = json ? cJSON_GetObjectItemCaseSensitive(json, "duty_percent") : nullptr;
  if (!cJSON_IsObject(json) ||
      cJSON_GetArraySize(json) != 1 + (requestedRevision ? 1 : 0) + (requestedDuty ? 1 : 0) ||
      !cJSON_IsString(command) || !command->valuestring) {
    cJSON_Delete(json);
    return sendState(request, false, "BAD_JSON", "400 Bad Request");
  }
  const bool isPwm = std::strcmp(command->valuestring, "PWM") == 0;
  int dutyPercent = 100;
  if (requestedDuty || isPwm) {
    if (!cJSON_IsNumber(requestedDuty) || !std::isfinite(requestedDuty->valuedouble) ||
        requestedDuty->valuedouble < 0 || requestedDuty->valuedouble > 100 ||
        static_cast<int>(requestedDuty->valuedouble) != requestedDuty->valuedouble) {
      cJSON_Delete(json);
      return sendState(request, false, "INVALID_DUTY", "400 Bad Request");
    }
    dutyPercent = static_cast<int>(requestedDuty->valuedouble);
  }
  const bool activation = dutyPercent > 0 && (isPwm ||
                          std::strcmp(command->valuestring, "PUMP_ON") == 0 ||
                          std::strcmp(command->valuestring, "TEST") == 0);
  uint32_t expectedRevision = 0;
  if (activation) {
    if (!cJSON_IsNumber(requestedRevision) || !std::isfinite(requestedRevision->valuedouble) ||
        requestedRevision->valuedouble < 0 ||
        requestedRevision->valuedouble > UINT32_MAX) {
      cJSON_Delete(json);
      return sendState(request, false, "REVISION_REQUIRED", "400 Bad Request");
    }
    expectedRevision = static_cast<uint32_t>(requestedRevision->valuedouble);
    if (expectedRevision != requestedRevision->valuedouble) {
      cJSON_Delete(json);
      return sendState(request, false, "BAD_REVISION", "400 Bad Request");
    }
  }
  const PumpResult result = executePumpCommand(command->valuestring, activation, expectedRevision, dutyPercent);
  cJSON_Delete(json);
  if (result == PumpResult::Busy) return sendState(request, false, "BUSY", "409 Conflict");
  if (result == PumpResult::Stale) return sendState(request, false, "STALE", "409 Conflict");
  if (result == PumpResult::Invalid) return sendState(request, false, "INVALID_DUTY", "400 Bad Request");
  if (result == PumpResult::Fault) return sendState(request, false, "PWM_FAULT", "503 Service Unavailable");
  if (result == PumpResult::Unknown) return sendState(request, false, "UNKNOWN_COMMAND", "400 Bad Request");
  return sendState(request);
}
}  // namespace

bool beginWebControl() {
  if (std::strlen(ODOR_AP_PASSWORD) < 8) return false;
  WiFi.persistent(false);
  WiFi.mode(WIFI_AP);
  if (!WiFi.softAPConfig(IPAddress(192, 168, 4, 1), IPAddress(192, 168, 4, 1),
                         IPAddress(255, 255, 255, 0)) ||
      !WiFi.softAP(kApSsid, ODOR_AP_PASSWORD, kApChannel, false, kApMaxClients)) return false;
  uint8_t bytes[16];
  esp_fill_random(bytes, sizeof(bytes));
  for (size_t i = 0; i < sizeof(bytes); ++i) snprintf(controlToken + i * 2, 3, "%02x", bytes[i]);
  httpd_config_t settings = HTTPD_DEFAULT_CONFIG();
  settings.task_priority = kHttpTaskPriority;
  settings.stack_size = 6144;
  settings.max_open_sockets = 4;
  settings.lru_purge_enable = true;
  settings.recv_wait_timeout = 1;
  settings.send_wait_timeout = 1;
  if (httpd_start(&server, &settings) != ESP_OK) return false;
  const httpd_uri_t routes[] = {
      {"/", HTTP_GET, handlePage, nullptr},
      {"/api/status", HTTP_GET, handleStatus, nullptr},
      {"/api/command", HTTP_POST, handleCommand, nullptr},
  };
  for (const auto& route : routes) {
    if (httpd_register_uri_handler(server, &route) != ESP_OK) {
      httpd_stop(server);
      server = nullptr;
      return false;
    }
  }
  printNetworkInfo();
  return true;
}

void printNetworkInfo() {
  Serial.printf("NETWORK MODE=AP SSID=%s IP=%s CLIENTS=%u WEB=%s\n",
                OdorConfig::kApSsid, WiFi.softAPIP().toString().c_str(),
                WiFi.softAPgetStationNum(), server ? "READY" : "OFFLINE");
}
