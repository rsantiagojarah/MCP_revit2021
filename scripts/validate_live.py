"""Functional checks scoped to the four walls created by create_demo.py in this Revit session."""
import json
import math
import pathlib
import statistics
import sys
import uuid

from mcp_client import McpClient
from create_demo import write_json


ROOT = pathlib.Path(__file__).resolve().parents[1]
REPORT = ROOT / "artifacts/live-validation.json"


def main():
    creation = json.loads((ROOT / "artifacts/live-created-rectangle.json").read_text(encoding="utf-8"))
    route = {key: creation["arguments"][key] for key in ("instanceId", "documentId")}
    ids = [item["elementId"] for item in creation["result"]["data"]["elements"]]
    if len(ids) != 4:
        raise RuntimeError("This check requires the four walls from the saved demo result.")
    report = {"route": route, "elementIds": ids, "checks": [], "operations": {}}

    def check(name, passed, detail=None):
        report["checks"].append({"name": name, "passed": bool(passed), "detail": detail})
        write_json(REPORT, report)
        if not passed:
            raise AssertionError(name)

    with McpClient(ROOT) as client:
        def info():
            return client.call("get_document_info", route)["data"]

        def heights():
            rows = client.call("get_element_parameters", dict(route, elementIds=ids,
                parameters=["bip:WALL_USER_HEIGHT_PARAM"]))["data"]["elements"]
            return {row["elementId"]: row["parameters"][0]["value"] for row in rows}

        def change(element, value, unit="autodesk.unit.unit:meters-1.0.0"):
            return {"elementId": element, "parameter": "bip:WALL_USER_HEIGHT_PARAM", "value": value, "unit": unit}

        def apply(label, changes):
            preview = client.call("set_parameters_batch", dict(route, changes=changes, dryRun=True))
            arguments = dict(route, changes=changes, dryRun=False,
                expectedRevision=preview["data"]["revision"], operationId=str(uuid.uuid4()))
            report["operations"][label] = {"arguments": arguments}
            write_json(REPORT, report)
            result = client.call_raw("set_parameters_batch", arguments)
            report["operations"][label]["result"] = result
            write_json(REPORT, report)
            return result, arguments

        document = info()
        check("project is active and editable", document["isActive"] and not document["isReadOnly"])
        first = client.call("find_elements", dict(route, category="OST_Walls", limit=2))["data"]
        second = client.call("find_elements", dict(route, category="OST_Walls", limit=2,
            afterId=first["nextAfterId"], expectedRevision=first["revision"]))["data"]
        page_ids = [item["elementId"] for page in (first, second) for item in page["elements"]]
        check("pagination returns exactly the four demo walls", sorted(page_ids) == sorted(ids), page_ids)
        filtered = client.call("find_elements", dict(route, category="OST_Walls", typeId=creation["arguments"]["wallTypeId"]))["data"]
        check("native wall type filter", set(ids).issubset({item["elementId"] for item in filtered["elements"]}))
        selection = client.call("get_selection", route)["data"]["elements"]
        selected_ids = [item["elementId"] for item in selection]
        # Selection is user-controlled and may change after ShowElements; validate the read, not a stale UI state.
        check("current selection can be read", len(selected_ids) == len(set(selected_ids)) and
            all(isinstance(element, int) and element > 0 for element in selected_ids), selected_ids)
        original = heights()
        check("all heights equal 2.70 m", all(math.isclose(value * 0.3048, 2.7, abs_tol=1e-8) for value in original.values()))
        changed = False
        try:
            preview_revision = info()["revision"]
            preview = client.call("set_parameters_batch", dict(route, dryRun=True, changes=[change(ids[0], 2.71)]))
            check("preview does not modify the document", heights() == original and info()["revision"] == preview_revision)
            changed = True  # Even an uncertain response must enter the restoration path.
            applied, arguments = apply("height_edit", [change(ids[0], 2.71)])
            check("height edit with Forge length units commits", not applied.get("isError"))
            expected = dict(original)
            expected[ids[0]] = 2.71 / 0.3048
            actual = heights()
            check("height conversion agrees with meters", all(math.isclose(actual[key], value, abs_tol=1e-8) for key, value in expected.items()))
            before_retry_revision = info()["revision"]
            repeated = client.call_raw("set_parameters_batch", arguments)
            check("edit retry returns cached result without a new revision", not repeated.get("isError") and
                repeated["structuredContent"]["data"] == applied["structuredContent"]["data"] and info()["revision"] == before_retry_revision)
            stale_args = dict(arguments, operationId=str(uuid.uuid4()), changes=[change(ids[0], 2.72)])
            stale = client.call_raw("set_parameters_batch", stale_args)
            check("stale revision is rejected", stale.get("isError") and stale["structuredContent"]["error"]["code"] == "REVISION_CONFLICT")
            before_invalid = heights()
            invalid, _ = apply("invalid_height_batch", [change(ids[0], 2.72), change(ids[1], -1)])
            after_invalid = heights()
            check("invalid batch rolls back all earlier changes", invalid.get("isError") and
                all(math.isclose(after_invalid[key], value, abs_tol=1e-8) for key, value in before_invalid.items()),
                invalid.get("structuredContent"))
        finally:
            if changed:
                actual = heights()
                restore = [change(key, value, "internal") for key, value in original.items()
                    if not math.isclose(actual[key], value, abs_tol=1e-10)]
                if restore:
                    restored, _ = apply("restore_original_heights", restore)
                    if restored.get("isError"):
                        raise RuntimeError("Restoration failed; inspect artifacts/live-validation.json.")
                final = heights()
                check("all original wall heights restored", all(math.isclose(final[key], value, abs_tol=1e-10) for key, value in original.items()))

        timings = [client.call("get_document_info", route)["metrics"] for _ in range(30)]
        total = sorted(item["totalMs"] for item in timings)
        report["readPerformance"] = {"samples": len(total), "medianTotalMs": statistics.median(total),
            "p95TotalMs": total[math.ceil(len(total) * .95) - 1],
            "medianApiMs": statistics.median(item["apiMs"] for item in timings),
            "note": "get_document_info on the small demo project; excludes model/client LLM latency."}
        report["passed"] = all(item["passed"] for item in report["checks"])
        write_json(REPORT, report)
        print(json.dumps(report, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main()
