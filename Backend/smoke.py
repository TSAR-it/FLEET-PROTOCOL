"""Exercise the API against a real database across a server restart."""

from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
import sys
import time
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen
from uuid import uuid4

BASE = f"http://127.0.0.1:{os.getenv('FLEET_HTTP_PORT', '8086')}"
TOKEN = os.environ["FLEET_API_TOKEN"]
RUNS = "/api/v1/runs"


def request(path, payload=None, authenticated=True):
    headers = {"Accept": "application/json"}
    if authenticated:
        headers["Authorization"] = "Bearer " + TOKEN
    if payload is not None:
        headers["Content-Type"] = "application/json"
        payload = json.dumps(payload).encode()
    try:
        stream = urlopen(Request(BASE + path, data=payload, headers=headers), timeout=12)
    except HTTPError as error:
        stream = error
    with stream:
        raw = stream.read()
        return stream.code, json.loads(raw) if raw else None


def wait_health(expected):
    for _ in range(40):
        try:
            if request("/health/ready", authenticated=False)[0] == expected:
                assert request("/health/live", authenticated=False)[0] == 200
                return
        except (URLError, TimeoutError, ConnectionError):
            pass
        time.sleep(1)
    raise RuntimeError(f"Readiness did not return HTTP {expected}")


def verify(summary):
    status, actual = request(f"{RUNS}/{summary['id']}")
    assert (status, actual) == (200, summary), (status, actual)
    status, replay = request(f"{RUNS}/{summary['id']}/replay")
    assert status == 200, status
    assert replay["id"] == summary["id"]
    assert replay["simulationBuild"] == summary["simulationBuild"]
    assert replay["scenarioVersion"] == summary["scenarioVersion"]
    assert replay["replayVersion"] == summary["replayVersion"]
    assert replay["ticksPerSecond"] == 30
    assert [frame["tick"] for frame in replay["frames"]] == list(range(241))
    assert len(replay["frames"][0]["ships"]) == 4
    assert [event["kind"] for event in replay["contacts"]] == [
        "projectileImpact", "projectileImpact", "shipCollision",
    ]
    assert [event["tick"] for event in replay["contacts"]] == [68, 87, 109]
    return replay


def verify_skirmish(summary):
    status, stored = request(f"{RUNS}/{summary['id']}")
    assert (status, stored) == (200, summary), (status, stored)
    status, replay = request(f"{RUNS}/{summary['id']}/replay")
    assert status == 200
    assert replay["scenarioId"] == "skirmish-p1"
    assert replay["replayVersion"] == 2
    assert replay["outcome"] == summary["outcome"] != "InProgress"
    assert len(replay["frames"]) == summary["finalTick"] + 1
    assert len(replay["frames"][0]["ships"]) == 4
    assert all(len(ship["systems"]["armor"]) == 6 for ship in replay["frames"][0]["ships"])
    assert any(contact["kind"] == "projectileImpact" for contact in replay["contacts"])
    return replay


def create(record):
    wait_health(200)
    assert request(f"{RUNS}/{uuid4()}", authenticated=False)[0] == 401
    assert request(f"{RUNS}/{uuid4()}")[0] == 404
    assert request(RUNS, {"requestId": str(uuid4()), "scenarioId": "unknown"})[0] == 400
    payload = {"requestId": str(uuid4()), "scenarioId": "range-p0"}
    with ThreadPoolExecutor(max_workers=4) as executor:
        replies = list(executor.map(lambda _: request(RUNS, payload), range(4)))
    assert sorted(status for status, _ in replies) == [200, 200, 200, 201], replies
    summary = replies[0][1]
    assert all(value == summary for _, value in replies)
    assert summary["projectileImpacts"] == 2 and summary["shipCollisions"] == 1
    assert request(RUNS, {**payload, "scenarioId": "different"})[0] == 409
    replay = verify(summary)
    skirmish_request = {"requestId": str(uuid4()), "scenarioId": "skirmish-p1"}
    status, skirmish = request(RUNS, skirmish_request)
    assert status == 201
    assert request(RUNS, skirmish_request) == (200, skirmish)
    skirmish_replay = verify_skirmish(skirmish)
    record.write_text(json.dumps({
        "summary": summary, "replay": replay, "skirmish": skirmish, "skirmishReplay": skirmish_replay,
    }))


mode = sys.argv[1]
if mode == "outage":
    wait_health(503)
else:
    record = Path(sys.argv[2])
    if mode == "create":
        create(record)
    elif mode == "verify":
        wait_health(200)
        saved = json.loads(record.read_text())
        assert verify(saved["summary"]) == saved["replay"]
        if "skirmish" in saved:
            assert verify_skirmish(saved["skirmish"]) == saved["skirmishReplay"]
        existing = saved["summary"]
        assert request(RUNS, {
            "requestId": existing["requestId"], "scenarioId": existing["scenarioId"],
        }) == (200, existing)
    else:
        raise ValueError(f"Unknown smoke mode: {mode}")
print(f"Backend smoke check passed: {mode}")
