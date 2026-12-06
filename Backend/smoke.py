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


def request(path, payload=None, authenticated=True, method=None):
    headers = {"Accept": "application/json"}
    if authenticated:
        headers["Authorization"] = "Bearer " + TOKEN
    if payload is not None:
        headers["Content-Type"] = "application/json"
        payload = json.dumps(payload).encode()
    try:
        stream = urlopen(
            Request(BASE + path, data=payload, headers=headers, method=method), timeout=12
        )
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


def create_campaign():
    path = f"/api/v1/campaigns/{uuid4()}"
    assert request(path, authenticated=False, method="PUT")[0] == 401
    status, opened = request(path, method="PUT")
    assert status == 200 and opened["revision"] == 0 and opened["credits"] == 160
    assert request(path, method="PUT") == (200, opened)
    purchase = {
        "requestId": str(uuid4()), "expectedRevision": 0, "action": "buy", "model": "P-K08-02-01"
    }
    orders = path + "/orders"
    competing_order = {**purchase, "requestId": str(uuid4())}
    with ThreadPoolExecutor(max_workers=2) as executor:
        results = list(executor.map(lambda body: request(orders, body), [purchase, competing_order]))
    assert sorted(status for status, _ in results) == [200, 409], results
    winner = next(i for i, (status, _) in enumerate(results) if status == 200)
    recorded = [purchase, competing_order][winner]
    bought = results[winner][1]
    assert bought["revision"] == 1 and bought["credits"] < opened["credits"]
    assert len(bought["fleet"]) == len(opened["fleet"]) + 1
    assert request(orders, recorded) == (200, bought)
    assert request(orders, {**recorded, "action": "repair"})[0] == 409
    invalid = {
        "requestId": str(uuid4()), "expectedRevision": 1, "action": "doctrine",
        "slot": -1, "source": "entry hold\nhold: hold"
    }
    assert request(orders, invalid)[0] == 400
    assert request(path) == (200, bought)
    sortie = {"requestId": str(uuid4()), "expectedRevision": 1, "action": "sortie"}
    status, settled = request(orders, sortie)
    assert status == 200 and settled["revision"] == 2, (status, settled)
    assert settled["operation"] == 1 and settled["lastReport"], settled
    assert request(path, method="PUT") == (200, settled)
    assert request(orders, sortie) == (200, settled)
    return {"path": path, "settled": settled, "order": recorded, "purchase": bought}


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
        "campaign": create_campaign(),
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
        if "campaign" in saved:
            campaign = saved["campaign"]
            assert request(campaign["path"]) == (200, campaign["settled"])
            assert request(campaign["path"] + "/orders", campaign["order"]) == (
                200, campaign["purchase"]
            )
        existing = saved["summary"]
        assert request(RUNS, {
            "requestId": existing["requestId"], "scenarioId": existing["scenarioId"],
        }) == (200, existing)
    else:
        raise ValueError(f"Unknown smoke mode: {mode}")
print(f"Backend smoke check passed: {mode}")
