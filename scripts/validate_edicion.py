"""Live validation of F4 (edit existing geometry and joins); needs the addin with F4 loaded.

python scripts/validate_edicion.py --instance ID --document ID --level ID [--out DIR]
Creates its own test walls and floor (far from the origin, in meters), edits them, and asserts
lengths with get_element_details. Every write is dryRun first, then applied with a fresh
operationId and the expectedRevision of the preview. Writes results.json to --out.
"""
import argparse
import datetime
import json
import math
import pathlib
import sys
import uuid

from mcp_client import McpClient

ROOT = pathlib.Path(__file__).resolve().parents[1]


def run(args):
    out = pathlib.Path(args.out) if args.out else ROOT / "artifacts" / ("edicion-" + datetime.datetime.now().strftime("%Y%m%d_%H%M%S"))
    out.mkdir(parents=True, exist_ok=True)
    report = {"instanceId": args.instance, "documentId": args.document, "cases": [], "operations": []}
    route = {"instanceId": args.instance, "documentId": args.document}

    def persist():
        report["summary"] = {s: sum(c["status"] == s for c in report["cases"]) for s in ("PASS", "FAIL", "SKIP")}
        (out / "results.json").write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8")

    with McpClient(ROOT) as client:
        def read(tool, **values):
            return client.call(tool, dict(route, **values))["data"]

        def apply(tool, **values):
            preview = client.call(tool, dict(route, **values, dryRun=True))["data"]
            arguments = dict(route, **values, dryRun=False, expectedRevision=preview["revision"], operationId=str(uuid.uuid4()))
            entry = {"tool": tool, "arguments": arguments, "plan": preview.get("plan")}
            report["operations"].append(entry)
            persist()
            payload = client.call(tool, arguments)
            entry["result"] = payload
            persist()
            return payload["data"].get("result", payload["data"])

        def case(name, action, skip=False):
            if skip:
                report["cases"].append({"name": name, "status": "SKIP"})
                print("SKIP " + name, flush=True)
                persist()
                return None
            try:
                value = action()
                report["cases"].append({"name": name, "status": "PASS", "result": value})
                print("PASS " + name, flush=True)
                return value
            except BaseException as exc:  # keep going so one failure does not hide the rest
                report["cases"].append({"name": name, "status": "FAIL", "error": str(exc)})
                print("FAIL " + name + ": " + str(exc), flush=True)
                return None
            finally:
                persist()

        def check(condition, message):
            if not condition:
                raise AssertionError(message)
            return {"verified": message}

        def details(eid):
            return read("get_element_details", elementIds=[eid], unit="meters")["elements"][0]

        def length(eid):
            loc = details(eid)["location"]
            return math.dist(loc["start"][:2], loc["end"][:2]), loc

        def near(value, expected, tol=0.01):
            return check(abs(value - expected) <= tol, "length %.4f ~ %.4f" % (value, expected))

        def types(category):
            return read("list_types", category=category, limit=200)["elements"]

        wall_types = types("OST_Walls")
        wall_type = next((t["elementId"] for t in wall_types if t.get("familyName", "") in ("Muro basico", "Muro básico", "Basic Wall")), wall_types[0]["elementId"] if wall_types else None)
        floors = types("OST_Floors")
        floor_type = floors[0]["elementId"] if floors else None
        if wall_type is None:
            raise RuntimeError("No wall types in the document.")

        segs = [
            {"start": [100, 0, 0], "end": [105, 0, 0]},     # A: extend, then arc
            {"start": [100, 10, 0], "end": [108, 10, 0]},   # B: split
            {"start": [120, 0, 0], "end": [123, 0, 0]},     # C: corner
            {"start": [126, -3, 0], "end": [126, -1, 0]},   # D: corner
            {"start": [140, 0, 0], "end": [145, 0, 0]},     # E: joins and join flags
        ]
        created = case("create_test_walls", lambda: apply("create_walls", segments=segs, levelId=args.level, wallTypeId=wall_type, height=3, unit="meters"))
        if not created:
            raise RuntimeError("Could not create the test walls.")
        a, b, c, d, e = [x["elementId"] for x in created["elements"]]

        # --- set_location_curve
        case("set_location_curve:extend", lambda: (
            apply("set_location_curve", items=[{"elementId": a, "segment": {"start": [100, 0, 0], "end": [107, 0, 0]}}], unit="meters"),
            near(length(a)[0], 7.0))[1])
        def rejected(code, action):
            try:
                action()
            except Exception as exc:  # noqa: BLE001 - the server error carries the code
                return check(code in str(exc), "rejected with " + code)
            raise AssertionError("expected " + code)

        # Revit keeps a wall's curve kind: a straight wall cannot become an arc. The tool must say so
        # and roll back, never report a silent no-op as success.
        case("set_location_curve:line_to_arc_rejected", lambda: (
            rejected("CURVE_CHANGE_NOT_APPLIED", lambda: apply("set_location_curve", items=[{"elementId": a, "segment": {"start": [100, 0, 0], "end": [106, 0, 0], "mid": [103, 1.5, 0]}}], unit="meters")),
            check(details(a)["location"]["curveType"] == "Line", "wall unchanged"))[1])
        arc_wall = case("create_arc_wall", lambda: apply("create_walls", segments=[{"start": [100, 20, 0], "end": [106, 20, 0], "mid": [103, 21.5, 0]}], levelId=args.level, wallTypeId=wall_type, height=3, unit="meters"))
        arc_id = arc_wall["elements"][0]["elementId"] if arc_wall else None
        case("set_location_curve:arc_to_arc", lambda: (
            apply("set_location_curve", items=[{"elementId": arc_id, "segment": {"start": [100, 20, 0], "end": [108, 20, 0], "mid": [104, 23, 0]}}], unit="meters"),
            check(details(arc_id)["location"]["curveType"] == "Arc", "wall still an arc"),
            near(length(arc_id)[0], 8.0))[2], skip=arc_id is None)

        # --- split_elements
        split = case("split_elements:wall", lambda: apply("split_elements", items=[{"elementId": b, "point": [103, 10, 0]}], unit="meters"))
        if split:
            new_id = split["items"][0]["newElementId"]
            case("split_elements:lengths", lambda: (near(length(b)[0], 3.0), near(length(new_id)[0], 5.0))[1])
        else:
            case("split_elements:lengths", None, skip=True)
        case("split_elements:rejects_end", lambda: check(
            client.call_raw("split_elements", dict(route, items=[{"elementId": c, "point": [120.01, 0, 0]}], unit="meters", dryRun=True)).get("isError"),
            "split near an end is rejected"))

        # --- trim_extend_corner
        case("trim_extend_corner", lambda: (
            apply("trim_extend_corner", pairs=[{"first": c, "second": d}], unit="meters"),
            near(length(c)[0], 6.0), near(length(d)[0], 3.0))[2])
        case("trim_extend_corner:rejects_parallel", lambda: check(
            client.call_raw("trim_extend_corner", dict(route, pairs=[{"first": a, "second": e}], unit="meters", dryRun=True)).get("isError"),
            "arc or parallel pair is rejected"))

        # --- joins wall <-> floor
        floor = None
        if floor_type is not None:
            floor = case("create_floor_for_join", lambda: apply("create_floor", levelId=args.level, typeId=floor_type, offset=1.0, unit="meters",
                                                                  points=[[140, -1, 0], [146, -1, 0], [146, 2, 0], [140, 2, 0]]))
        fid = floor.get("elements", [floor])[0]["elementId"] if floor else None
        case("join_geometry", lambda: (
            apply("join_geometry", pairs=[{"first": e, "second": fid}]),
            check(len(read("get_joined_elements", elementIds=[e])["elements"][0]["joined"]) >= 1, "wall reports a joined element"))[1], skip=fid is None)
        case("join_geometry:skips_already_joined", lambda: check(
            apply("join_geometry", pairs=[{"first": e, "second": fid}])["pairs"][0]["status"] == "skipped_already_joined", "second join is skipped"), skip=fid is None)
        case("switch_join_order", lambda: (
            lambda before: (apply("switch_join_order", pairs=[{"first": e, "second": fid}]),
                            check(read("get_joined_elements", elementIds=[e])["elements"][0]["joined"][0]["elementCutsJoined"] != before, "cut order flipped"))[1]
        )(read("get_joined_elements", elementIds=[e])["elements"][0]["joined"][0]["elementCutsJoined"]), skip=fid is None)
        case("unjoin_geometry", lambda: (
            apply("unjoin_geometry", pairs=[{"first": e, "second": fid}]),
            check(not read("get_joined_elements", elementIds=[e])["elements"][0]["joined"], "no joined elements remain"))[1], skip=fid is None)

        # --- wall join flags
        case("set_wall_join_allowed:disallow", lambda: check(
            not apply("set_wall_join_allowed", elementIds=[e], end="both", allowed=False)["walls"][0]["startAllowed"], "start join disallowed"))
        case("set_wall_join_allowed:allow", lambda: check(
            apply("set_wall_join_allowed", elementIds=[e], end="both", allowed=True)["walls"][0]["endAllowed"], "end join allowed"))

    failed = [c for c in report["cases"] if c["status"] == "FAIL"]
    print(json.dumps(report["summary"]))
    print("Report: " + str(out / "results.json"))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser()
    parser.add_argument("--instance", required=True)
    parser.add_argument("--document", required=True)
    parser.add_argument("--level", required=True, type=int)
    parser.add_argument("--out")
    sys.exit(run(parser.parse_args()))
