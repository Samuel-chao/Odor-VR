"""Validate and compare three completed M2 desktop simulation sessions."""

import argparse
import csv
import json
import math
import sys
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path


STATIONS = (
    ("S1_Door", "E_BELL", 3.0),
    ("S2_Bed", "E_KEY", 2.5),
    ("S3_Bench", "E_POTS", 3.0),
)
PAIRING = {"A": "E_KEY", "B": "E_BELL", "C": "E_POTS"}
EVENT_COLUMNS = ("t_unity", "t_utc", "state", "event", "detail")
ATTENTION_COLUMNS = (
    "eventId", "paired", "trigger_t", "onset_t", "trigger_mode",
    "angle_at_onset_deg", "min_angle_first_1s_deg", "attended",
)
GAZE_COLUMNS = (
    "t_unity", "head_pos_xyz", "head_rot_quat", "eye_valid",
    "eye_origin_xyz", "eye_dir_xyz", "hit_object",
)
RATING_COLUMNS = ("station", "plant", "value", "rt_ms")
EARLY_EPSILON = 0.002
STATION_CHAIN = (
    "STATE_ENTER", "FADE_IN", "RATING_SHOWN", "RATING_DONE",
    "EVENT_ARMED", "EVENT_TRIGGER", "EVENT_ONSET", "EVENT_END",
    "RATING_SHOWN", "RATING_DONE", "FADE_OUT",
)


@dataclass
class Event:
    time: float
    state: str
    name: str
    detail: str
    fields: dict

    @property
    def signature(self):
        return self.state, self.name, self.fields.get("eventId", self.fields.get("plant", ""))


def require(condition, message):
    if not condition:
        raise ValueError(message)


def number(value, label, minimum=0, maximum=math.inf):
    try:
        parsed = float(value)
    except (TypeError, ValueError) as error:
        raise ValueError(f"{label} must be numeric, got {value!r}") from error
    require(math.isfinite(parsed) and minimum <= parsed <= maximum,
            f"{label} is outside its valid range: {value!r}")
    return parsed


def truth(value, label):
    require(value in ("true", "false"), f"{label} is not true or false: {value!r}")
    return value == "true"


def read_csv(path, fields):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream)
        require(tuple(reader.fieldnames or ()) == fields, f"{path.name} has the wrong header")
        for row in reader:
            require(None not in row and None not in row.values(),
                    f"{path.name} has an incomplete or extra cell at line {reader.line_num}")
            yield row


def read_events(directory):
    events = []
    for row in read_csv(directory / "events.csv", EVENT_COLUMNS):
        time = number(row["t_unity"], "event time")
        if events:
            require(time >= events[-1].time, f"nonmonotonic event time at {row['event']}")
        utc = row["t_utc"]
        require(len(utc) == 24, f"event UTC time needs millisecond precision: {utc!r}")
        datetime.strptime(utc, "%Y-%m-%dT%H:%M:%S.%fZ")
        fields = dict(piece.split("=", 1) for piece in row["detail"].split(";") if "=" in piece)
        events.append(Event(time, row["state"], row["event"], row["detail"], fields))
    return events


def delay(actual, expected, label, upper_slack=None):
    require(actual + EARLY_EPSILON >= expected,
            f"{label} was too early: {actual:.3f} s, expected at least {expected:.3f} s")
    if upper_slack is not None:
        require(actual <= expected + upper_slack,
                f"{label} was late: {actual:.3f} s, expected {expected:.3f} s plus frame slack")


def station_events(rows, station, chain):
    entries = [row for row in rows if row.state == station and row.name != "RATING_WARN"]
    actual = tuple(row.name for row in entries)
    require(actual == chain, f"{station} event chain differs: {actual}")
    return entries


def check_attention(attention, event_id, is_paired, forced, trigger, onset):
    require(attention["eventId"] == event_id, f"unexpected event_attention row for {event_id}")
    require(truth(attention["paired"], f"{event_id} attention paired") == is_paired,
            f"{event_id} attention paired flag differs")
    expected_mode = "forced" if forced else "gaze"
    require(attention["trigger_mode"] == expected_mode, f"{event_id} attention trigger mode differs")
    for key, record in (("trigger_t", trigger), ("onset_t", onset)):
        value = number(attention[key], f"{event_id} {key}")
        require(abs(value - record.time) <= EARLY_EPSILON,
                f"{event_id} attention {key} does not match events.csv")
    angle = number(attention["angle_at_onset_deg"], f"{event_id} onset angle", maximum=180)
    minimum = number(attention["min_angle_first_1s_deg"], f"{event_id} minimum angle", maximum=180)
    require(minimum <= angle + EARLY_EPSILON, f"{event_id} minimum angle exceeds onset angle")
    require(truth(attention["attended"], f"{event_id} attended") == (minimum <= 30),
            f"{event_id} attended flag differs from the 30-degree rule")


def check_ratings(records, logged):
    for row, (station, plant, event) in zip(records, logged):
        require((row["station"], row["plant"]) == (station, plant),
                f"expected ratings.csv row for {station} plant {plant}")
        value = number(row["value"], "rating value", 1, 5)
        response = number(row["rt_ms"], "rating response time")
        require(value.is_integer() and value == number(event.fields.get("value"), "logged rating"),
                f"{station} plant {plant} rating differs between CSV files")
        logged_response = number(event.fields.get("rt_ms"), "logged rating response time")
        require(abs(response - logged_response) <= 0.001,
                f"{station} plant {plant} response time differs between CSV files")


def check_gaze(directory):
    count = 0
    prior = -math.inf
    for row in read_csv(directory / "gaze.csv", GAZE_COLUMNS):
        time = number(row["t_unity"], "gaze time")
        require(time >= prior, "nonmonotonic gaze sample time")
        require(not truth(row["eye_valid"], "eye_valid"), "desktop gaze must mark eye tracking unavailable")
        for name, length in (("head_pos_xyz", 3), ("head_rot_quat", 4)):
            components = row[name].split()
            require(len(components) == length, f"wrong component count for {name}")
            for component in components:
                number(component, name, -math.inf)
        count += 1
        prior = time
    require(count > 0, "there are no gaze samples")
    return count


def check_odor(odor_events, config, paired_event, trigger, onset):
    if config["enabled"] is False or paired_event is None:
        require(not odor_events, "an unpaired or odor-disabled run logged an odor command")
        return
    require(len(odor_events) == 1 and odor_events[0].name == "ODOR_CMD",
            "expected exactly one simulated ODOR_CMD")
    command = odor_events[0]
    expected = f"PULSE {config['channel']} {config['pulseMs']} {config['duty']}"
    require(command.state == trigger.state and command.fields == {
        "mode": "simulated", "eventId": paired_event, "command": expected,
    }, f"wrong simulated command detail: {command.detail!r}")
    require(trigger.time - EARLY_EPSILON <= command.time <= onset.time + EARLY_EPSILON,
            f"{paired_event} simulated command is outside its trigger-to-onset interval")


def validate_run(directory, frame_slack):
    session = json.loads((directory / "session.json").read_text(encoding="utf-8-sig"))
    require(session["endStatus"] == "completed", "session did not complete")
    require(session["desktopSimEffective"] is True and session["odorSimulatedEffective"] is True,
            "session did not run in desktop and odor simulation mode")
    config = session["config"]
    version = config["version"]
    require(version in (*PAIRING, "NONE"), f"unexpected version {version!r}")
    paired_event = PAIRING.get(version)
    timing = config["timing"]
    lead = number(config["odor"]["odorLeadMs"], "odor lead milliseconds") / 1000
    all_events = read_events(directory)
    odor = [row for row in all_events if row.name.startswith("ODOR_")]
    events = [row for row in all_events if not row.name.startswith("ODOR_")]
    attention = list(read_csv(directory / "event_attention.csv", ATTENTION_COLUMNS))
    ratings = list(read_csv(directory / "ratings.csv", RATING_COLUMNS))
    require(len(attention) == 3, f"expected 3 attention rows, got {len(attention)}")
    require(len(ratings) == 6, f"expected 6 ratings, got {len(ratings)}")

    entry = station_events(events, "S0_Entrance", ("SESSION_START", "STATE_ENTER", "FADE_OUT"))
    finish = station_events(events, "S4_Exit", ("STATE_ENTER", "FADE_IN", "FADE_OUT", "SESSION_END"))
    require(finish[-1].detail == "completed", "events.csv does not end with completed status")
    delay(entry[2].time - entry[1].time, timing["entranceSec"], "entrance dwell", frame_slack)
    delay(finish[2].time - finish[0].time, timing["exitSec"], "exit dwell", frame_slack)
    delay(finish[3].time - finish[2].time, timing["fadeSec"], "final fade", frame_slack)

    ordered = entry.copy()
    rating_records = []
    previous_onset = None
    paired_trigger = paired_onset = None
    trigger_modes = []
    for (station, event_id, duration), attention_row in zip(STATIONS, attention):
        chain = station_events(events, station, STATION_CHAIN)
        entered, faded, a_shown, a_done, armed, trigger, onset, ended, b_shown, b_done, fade_out = chain
        delay(entered.time - ordered[-1].time, timing["fadeSec"], f"{station} fade-out", frame_slack)
        delay(a_shown.time - faded.time, timing["fadeSec"] + 2, f"{station} plant A", frame_slack)
        delay(armed.time - a_done.time, timing["armDelaySec"], f"{event_id} arm delay")
        if previous_onset is not None:
            delay(armed.time - previous_onset.time, timing["minInterEventSec"], f"{event_id} inter-event gap")
        previous_onset = onset
        delay(onset.time - trigger.time, lead, f"{event_id} lead", frame_slack)
        delay(ended.time - onset.time, duration, f"{event_id} animation duration", frame_slack)
        delay(b_shown.time - onset.time, timing["ratingBDelaySec"], f"{station} plant B", frame_slack)
        delay(fade_out.time - entered.time, timing["stationMinSec"], f"{station} minimum dwell")
        for record in (armed, trigger, onset, ended):
            require(record.fields.get("eventId") == event_id,
                    f"{station} {record.name} does not identify {event_id}")
        is_paired = event_id == paired_event
        require(truth(trigger.fields.get("paired"), f"{event_id} paired") == is_paired,
                f"{event_id} has the wrong paired flag for {version}")
        if is_paired:
            paired_trigger, paired_onset = trigger, onset
        forced = truth(trigger.fields.get("forced"), f"{event_id} forced")
        angle = number(trigger.fields.get("angle_deg"), f"{event_id} trigger angle", maximum=180)
        if forced:
            delay(trigger.time - armed.time, timing["maxArmWaitSec"], f"{event_id} forced timeout", frame_slack)
        else:
            require(angle <= timing["gazeAngleDeg"] + EARLY_EPSILON,
                    f"{event_id} triggered outside the configured gaze angle")
        check_attention(attention_row, event_id, is_paired, forced, trigger, onset)
        trigger_modes.append(attention_row["trigger_mode"])
        for plant, shown, done in (("A", a_shown, a_done), ("B", b_shown, b_done)):
            require(shown.fields.get("plant") == done.fields.get("plant") == plant,
                    f"{station} is missing the expected plant {plant} rating")
            rating_records.append((station, plant, done))
        ordered.extend(chain)

    delay(finish[0].time - ordered[-1].time, timing["fadeSec"], "exit station fade-out", frame_slack)
    ordered.extend(finish)
    require(ordered == [row for row in events if row.name != "RATING_WARN"],
            "events from different stations are interleaved or out of order")
    check_ratings(ratings, rating_records)
    check_odor(odor, config["odor"], paired_event, paired_trigger, paired_onset)
    gaze_count = check_gaze(directory)
    elapsed = finish[-1].time - entry[1].time
    print(f"{version}: 5 stations, 3 events ({', '.join(trigger_modes)}), "
          f"6 ratings, {gaze_count} gaze samples, {elapsed:.3f} s")
    return version, (timing, lead), [row.signature for row in events]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directories", type=Path, nargs=3, metavar="SESSION_DIR")
    parser.add_argument("--frame-slack", type=float, default=0.25,
                        help="maximum permitted scheduling lateness in seconds (default 0.25)")
    args = parser.parse_args()
    try:
        number(args.frame_slack, "frame slack")
        runs = {}
        for directory in args.directories:
            try:
                version, settings, sequence = validate_run(directory, args.frame_slack)
            except (OSError, KeyError, TypeError, ValueError) as error:
                raise ValueError(f"{directory}: {error}") from error
            require(version not in runs, f"duplicate version {version}")
            runs[version] = settings, sequence
        require(set(runs) == set(PAIRING), "sessions must contain versions A, B and C")
        for version in ("B", "C"):
            require(runs[version][0] == runs["A"][0], f"version {version} uses different timing parameters")
            require(runs[version][1] == runs["A"][1],
                    f"version {version} has a different station or event sequence")
    except ValueError as error:
        print(f"M2 comparison failed: {error}", file=sys.stderr)
        return 1
    print("M2 comparison passed: A, B and C have identical station and event sequences.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
