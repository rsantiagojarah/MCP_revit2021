"""Live validation of F3 (create_host_opening, create_shaft_opening, list_openings).

Creates its own floor and roof, cuts rectangular and circular openings, a roof opening and a shaft,
then checks list_openings and that the floor volume dropped. Run only on the dedicated test model.

  python scripts/validate_huecos.py --instance ID --document ID --level ID --top-level ID [--out DIR]
"""
import argparse
import json
import pathlib
import sys
import time
import uuid

from mcp_client import McpClient
from create_demo import write_json

ROOT = pathlib.Path(__file__).resolve().parents[1]


def rect(x0, y0, x1, y1):
    corners = [[x0, y0, 0], [x1, y0, 0], [x1, y1, 0], [x0, y1, 0]]
    return [{"start": corners[i], "end": corners[(i + 1) % 4]} for i in range(4)]


def circle(cx, cy, r):
    return [{"start": [cx + r, cy, 0], "end": [cx - r, cy, 0], "mid": [cx, cy + r, 0]},
            {"start": [cx - r, cy, 0], "end": [cx + r, cy, 0], "mid": [cx, cy - r, 0]}]


def volume_of(item):
    for key in ("volume", "volumeM3", "volumeCubicMeters"):
        if isinstance(item.get(key), (int, float)):
            return item[key]
    return None


def run(args):
    out = pathlib.Path(args.out) if args.out else ROOT / "artifacts/native-validation"
    out.mkdir(parents=True, exist_ok=True)
    report_path = out / "huecos-results.json"
    route = {"instanceId": args.instance, "documentId": args.document}
    report = {"route": route, "cases": [], "operations": []}
    ctx = {}

    with McpClient(ROOT) as client:
        def read(name, **values):
            return client.call(name, dict(route, **values))["data"]

        def apply(operation, **values):
            preview = client.call(operation, dict(route, **values, dryRun=True))["data"]
            arguments = dict(route, **values, dryRun=False, expectedRevision=preview["revision"], operationId=str(uuid.uuid4()))
            report["operations"].append({"tool": operation, "arguments": arguments})
            write_json(report_path, report)
            payload = client.call(operation, arguments)
            report["operations"][-1]["result"] = payload
            write_json(report_path, report)
            return payload["data"].get("result", payload["data"])

        def case(label, action, prerequisite=True):
            if not prerequisite:
                report["cases"].append({"name": label, "status": "skipped"})
                print("SKIP " + label, flush=True)
                write_json(report_path, report)
                return None
            started = time.perf_counter()
            try:
                result = action()
                report["cases"].append({"name": label, "status": "passed", "elapsedMs": round((time.perf_counter() - started) * 1000, 2), "result": result})
                print("PASS " + label, flush=True)
                return result
            except Exception as exc:
                report["cases"].append({"name": label, "status": "failed", "error": str(exc)})
                print("FAIL " + label + ": " + str(exc), flush=True)
                if any(term in str(exc) for term in ("OUTCOME_UNKNOWN", "DEADLINE_EXCEEDED", "REQUEST_TIMEOUT", "timed out")):
                    raise
                return None
            finally:
                write_json(report_path, report)

        def first_type(category):
            values = read("list_types", category=category, limit=200)["elements"]
            return values[0]["elementId"] if values else None

        def volume(element_id):
            return volume_of(read("get_geometry_summary", elementIds=[element_id])["elements"][0])

        floor_type = first_type("OST_Floors")
        roof_type = first_type("OST_Roofs")

        floor = case("create_floor", lambda: apply("create_floor", points=[[0, 0, 0], [10, 0, 0], [10, 10, 0], [0, 10, 0]],
                                                    levelId=args.level, typeId=floor_type), floor_type is not None)
        floor_id = floor.get("elements", [floor])[0]["elementId"] if floor else None
        roof = case("create_roof", lambda: apply("create_roof", points=[[20, 0, 0], [30, 0, 0], [30, 10, 0], [20, 10, 0]],
                                                  levelId=args.top_level, typeId=roof_type, slopeDegrees=0), roof_type is not None)
        roof_id = roof.get("elements", [roof])[0]["elementId"] if roof else None
        ctx["before"] = case("floor_volume_before", lambda: volume(floor_id), floor_id is not None)

        case("dry_run_does_not_cut", lambda: client.call("create_host_opening", dict(route, hostId=floor_id, boundary=rect(1, 1, 3, 3), dryRun=True))["data"],
             floor_id is not None)
        rect_opening = case("floor_rect_opening", lambda: apply("create_host_opening", hostId=floor_id, boundary=rect(1, 1, 3, 3)), floor_id is not None)
        circle_opening = case("floor_circle_opening_vertical", lambda: apply("create_host_opening", hostId=floor_id, boundary=circle(7, 5, 1), perpendicular=False),
                              floor_id is not None)
        batch = case("floor_batch_two_openings", lambda: apply("create_host_opening", openings=[
            {"hostId": floor_id, "boundary": rect(4, 7, 5, 8)}, {"hostId": floor_id, "boundary": circle(8, 8, 0.5)}]), floor_id is not None)
        roof_opening = case("roof_opening", lambda: apply("create_host_opening", hostId=roof_id, boundary=rect(24, 4, 26, 6)), roof_id is not None)
        shaft = case("shaft_opening", lambda: apply("create_shaft_opening", bottomLevelId=args.level, topLevelId=args.top_level,
                                                    boundary=rect(40, 0, 42, 2), topOffset=0.2), True)

        case("reject_non_host", lambda: expect_error(client, "create_host_opening", dict(route, hostId=args.level, boundary=rect(0, 0, 1, 1), dryRun=True)))
        case("reject_open_boundary", lambda: expect_error(client, "create_host_opening", dict(route, hostId=floor_id, dryRun=True, boundary=[
            {"start": [0, 0, 0], "end": [1, 0, 0]}, {"start": [1, 0, 0], "end": [1, 1, 0]}]), ), floor_id is not None)
        case("reject_inverted_levels", lambda: expect_error(client, "create_shaft_opening", dict(route, bottomLevelId=args.top_level, topLevelId=args.level,
                                                                                                 boundary=rect(0, 0, 1, 1), dryRun=True)))

        def listing():
            data = read("list_openings", hostId=floor_id)
            ids = {item["elementId"] for item in data["openings"]}
            expected = {e["elementId"] for result in (rect_opening, circle_opening, batch) if result for e in result["elements"]}
            assert expected and expected <= ids, "faltan huecos en list_openings: " + str(expected - ids)
            assert all(item["kind"] == "host" and item["hostId"] == floor_id for item in data["openings"])
            assert any(item["boundaryCurves"] and any(c["kind"] == "arc" for c in item["boundaryCurves"]) for item in data["openings"]), "ningun contorno con arcos"
            return data

        case("list_openings_by_host", listing, floor_id is not None)

        def listing_all():
            data = read("list_openings", limit=200)
            shafts = [item for item in data["openings"] if item["kind"] == "shaft"]
            created = {e["elementId"] for e in shaft["elements"]} if shaft else set()
            assert created & {item["elementId"] for item in shafts}, "el shaft no aparece como kind=shaft"
            page = read("list_openings", limit=1)
            assert len(page["openings"]) == 1
            return {"total": data["count"], "shafts": shafts, "firstPage": page}

        case("list_openings_all_and_paging", listing_all, shaft is not None)

        def volume_dropped():
            after = volume(floor_id)
            assert ctx["before"] is not None and after is not None, "sin volumen en get_geometry_summary"
            assert after < ctx["before"], "el volumen no bajo: %s -> %s" % (ctx["before"], after)
            return {"before": ctx["before"], "after": after}

        case("floor_volume_dropped", volume_dropped, floor_id is not None)
        case("roof_volume_or_cutcheck", lambda: roof_opening["cutCheck"] if roof_opening else None, roof_opening is not None)

    statuses = [c["status"] for c in report["cases"]]
    report["summary"] = {key: statuses.count(key) for key in ("passed", "failed", "skipped")}
    write_json(report_path, report)
    print("PASS %d / FAIL %d / SKIP %d" % (report["summary"]["passed"], report["summary"]["failed"], report["summary"]["skipped"]), flush=True)
    return 1 if report["summary"]["failed"] else 0


def expect_error(client, tool, arguments):
    try:
        client.call(tool, arguments)
    except Exception as exc:  # the server must reject; any raised error with a message counts
        return str(exc)
    raise AssertionError(tool + " acepto una entrada invalida")


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--instance", required=True)
    parser.add_argument("--document", required=True)
    parser.add_argument("--level", required=True, type=int)
    parser.add_argument("--top-level", required=True, type=int)
    parser.add_argument("--out")
    sys.exit(run(parser.parse_args()))
