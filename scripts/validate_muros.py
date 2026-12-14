"""Live validation of wall constraints (create_walls topLevelId, set/get_wall_constraints).

Usage: python scripts/validate_muros.py --instance ID --document ID --level ID --top-level ID [--out DIR]
Creates walls in the given document: use a scratch model only.
"""
from __future__ import annotations

import argparse
import json
import pathlib
import sys
import time
import uuid

from mcp_client import McpClient

ROOT = pathlib.Path(__file__).resolve().parents[1]
TOL = 0.005  # meters


def run(options):
    folder = pathlib.Path(options.out) if options.out else ROOT / "artifacts/native-validation"
    folder.mkdir(parents=True, exist_ok=True)
    report_path = folder / "muros-results.json"
    route = {"instanceId": options.instance, "documentId": options.document}
    report = {"route": route, "cases": [], "operations": []}

    def save():
        report_path.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")

    with McpClient(ROOT) as client:
        def read(name, **values):
            return client.call(name, dict(route, **values))["data"]

        def apply(operation, **values):
            preview = client.call(operation, dict(route, **values, dryRun=True))["data"]
            arguments = dict(route, **values, dryRun=False, expectedRevision=preview["revision"], operationId=str(uuid.uuid4()))
            report["operations"].append({"tool": operation, "preview": preview, "arguments": arguments})
            save()
            payload = client.call(operation, arguments)
            report["operations"][-1]["result"] = payload
            save()
            return payload["data"].get("result", payload["data"]), preview

        def case(label, action, *, prerequisite=True):
            if not prerequisite:
                report["cases"].append({"name": label, "status": "skipped"})
                print("SKIP " + label, flush=True)
                return None
            started = time.perf_counter()
            try:
                result = action()
                report["cases"].append({"name": label, "status": "passed", "elapsedMs": round((time.perf_counter() - started) * 1000, 2)})
                print("PASS " + label, flush=True)
                return result
            except Exception as exc:  # noqa: BLE001 - report and continue
                report["cases"].append({"name": label, "status": "failed", "error": str(exc)})
                print("FAIL " + label + ": " + str(exc), flush=True)
                if any(term in str(exc) for term in ("OUTCOME_UNKNOWN", "DEADLINE_EXCEEDED", "REQUEST_TIMEOUT", "timed out")):
                    raise
                return None
            finally:
                save()

        def expect(condition, message):
            if not condition:
                raise AssertionError(message)

        def near(a, b):
            return a is not None and abs(a - b) < TOL

        def constraints(ids):
            return {item["elementId"]: item for item in read("get_wall_constraints", elementIds=ids, unit="meters")["items"]}

        levels = {item["elementId"]: item for item in read("list_levels")["items"]}
        base, top = levels.get(options.level), levels.get(options.top_level)
        expect(base and top, "--level and --top-level must be levels of the document")
        span = top["elevation"] - base["elevation"]  # meters assumed by list_levels in the document units
        wall_types = read("list_types", category="OST_Walls", limit=200)["elements"]
        wall_type = next((t["elementId"] for t in wall_types if t.get("familyName", "") in ("Muro básico", "Basic Wall")), None)
        expect(wall_type, "no basic wall type found")

        created = case("create_walls con topLevelId y topOffset", lambda: apply(
            "create_walls", segments=[{"start": [20, 0, 0], "end": [24, 0, 0]}, {"start": [20, 3, 0], "end": [24, 3, 0]}],
            levelId=options.level, wallTypeId=wall_type, height=1.0, topLevelId=options.top_level, topOffset=-0.2, unit="meters")[0])
        ids = [e["elementId"] for e in created["elements"]] if created else []
        if ids:
            def check_created():
                state = constraints(ids)
                for wall in state.values():
                    expect(wall["topConstraint"] == "level" and wall["topLevelId"] == options.top_level, "top constraint not level")
                    expect(near(wall["topOffset"], -0.2), "topOffset %r" % wall["topOffset"])
                    expect(wall["baseLevelId"] == options.level, "base level")
            case("get_wall_constraints lee lo creado", check_created)
        case("create_walls rechaza topOffset sin topLevelId", lambda: expect_error(client, route, options.level, wall_type), prerequisite=bool(wall_type))

        if ids:
            def offsets():
                apply("set_wall_constraints", elementIds=ids, baseOffset=0.1, topOffset=0.3, unit="meters")
                for wall in constraints(ids).values():
                    expect(near(wall["baseOffset"], 0.1) and near(wall["topOffset"], 0.3), "offsets not applied")
                    expect(near(wall["height"], span + 0.2), "height %r vs %r" % (wall["height"], span + 0.2))
            case("set_wall_constraints cambia desfases", offsets)

            def unconnected():
                result, preview = apply("set_wall_constraints", elementIds=ids[:1], topConstraint="unconnected", unconnectedHeight=2.5, unit="meters")
                expect(preview["plan"]["walls"][0]["after"]["topConstraint"] == "unconnected", "plan after")
                wall = constraints(ids[:1])[ids[0]]
                expect(wall["topConstraint"] == "unconnected" and near(wall["unconnectedHeight"], 2.5), "unconnected state %r" % wall)
            case("set_wall_constraints pasa a no conectada 2.5 m", unconnected)

            def back_to_level():
                apply("set_wall_constraints", elementIds=ids[:1], topConstraint="level", topLevelId=options.top_level, topOffset=0, unit="meters")
                wall = constraints(ids[:1])[ids[0]]
                expect(wall["topConstraint"] == "level" and near(wall["topOffset"], 0), "back to level %r" % wall)
                expect(near(wall["height"], span - 0.1), "height %r vs %r" % (wall["height"], span - 0.1))
            case("set_wall_constraints vuelve a nivel superior", back_to_level)

            def invalid_rejected():
                try:
                    client.call("set_wall_constraints", dict(route, elementIds=ids, topLevelId=options.level, topOffset=-1.0, unit="meters", dryRun=True))
                except RuntimeError:
                    return
                raise AssertionError("top below base accepted")
            case("set_wall_constraints rechaza tope bajo la base", invalid_rejected)

            case("get_wall_constraints expone banderas de anclaje", lambda: expect(
                all("topAttached" in w and "bottomAttached" in w for w in constraints(ids).values()), "missing attachment flags"))

    summary = {key: sum(1 for c in report["cases"] if c["status"] == key) for key in ("passed", "failed", "skipped")}
    report["summary"] = summary
    save()
    print(str(report_path), flush=True)
    print(json.dumps(summary), flush=True)
    return 1 if summary["failed"] else 0


def expect_error(client, route, level, wall_type):
    try:
        client.call("create_walls", dict(route, segments=[{"start": [30, 0, 0], "end": [34, 0, 0]}], levelId=level, wallTypeId=wall_type, height=2, topOffset=1, dryRun=True))
    except RuntimeError:
        return
    raise AssertionError("topOffset without topLevelId accepted")


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--instance", required=True)
    parser.add_argument("--document", required=True)
    parser.add_argument("--level", required=True, type=int)
    parser.add_argument("--top-level", required=True, type=int, dest="top_level")
    parser.add_argument("--out")
    sys.exit(run(parser.parse_args()))
