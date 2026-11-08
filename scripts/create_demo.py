"""Preview/apply one 4 x 3 x 2.7 m wall rectangle using MCP, with a saved operation ID."""
import argparse
import json
import pathlib
import sys
import uuid

from mcp_client import McpClient


ROOT = pathlib.Path(__file__).resolve().parents[1]
INTENT = ROOT / "artifacts/demo-operation.json"
REPORT = ROOT / "artifacts/live-created-rectangle.json"


def write_json(path, value):
    temporary = path.with_suffix(path.suffix + ".tmp")
    temporary.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding="utf-8")
    temporary.replace(path)


def run():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true", help="Apply after preview; otherwise only preview.")
    parser.add_argument("--instance", help="Required when more than one Revit instance is running.")
    parser.add_argument("--level", default="Nivel 1")
    parser.add_argument("--wall-type", default="Por defecto - 20 cm")
    options = parser.parse_args()
    with McpClient(ROOT) as client:
        if options.apply and INTENT.exists():
            prior = json.loads(INTENT.read_text(encoding="utf-8"))
            previous_args = prior["arguments"]
            status = client.call("get_operation_status", {
                "instanceId": previous_args["instanceId"], "operationId": previous_args["operationId"],
            })["data"]
            if status["state"] != "not_found":
                print(json.dumps({"existingOperation": status, "message": "No se ha creado un segundo recinto."}, ensure_ascii=False, indent=2))
                return
            # Reuse the exact original args if the previous send was interrupted before reaching Revit.
            result = client.call("create_wall_rectangle", previous_args)
            prior["result"] = result
            write_json(INTENT, prior)
            print(json.dumps(result, ensure_ascii=False, indent=2))
            return

        instances = client.call("list_revit_instances")["data"]["instances"]
        if options.instance:
            instances = [i for i in instances if i["instanceId"] == options.instance]
        if len(instances) != 1:
            raise RuntimeError("Se requiere una instancia unica; usa --instance para elegirla.")
        route = {"instanceId": instances[0]["instanceId"]}
        documents = client.call("list_documents", route)["data"]["documents"]
        active = [d for d in documents if d["isActive"] and not d["isFamily"] and not d["isLinked"]]
        if len(active) != 1:
            raise RuntimeError("Abre un proyecto editable de ensayo en Revit.")
        route["documentId"] = active[0]["documentId"]
        levels = client.call("find_elements", dict(route, category="OST_Levels", limit=200))["data"]["elements"]
        types = client.call("list_types", dict(route, category="OST_Walls", limit=200))["data"]["elements"]
        level = next((item for item in levels if item["name"] == options.level), None)
        wall_type = next((item for item in types if item["name"] == options.wall_type), None)
        if not level or not wall_type:
            raise RuntimeError("No se encontro el nivel o tipo solicitado; usa --level y --wall-type.")
        parameters = dict(route, levelId=level["elementId"], wallTypeId=wall_type["elementId"],
                          width=4, depth=3, height=2.7, originX=0, originY=0, unit="meters", showElements=True)
        preview = client.call("create_wall_rectangle", dict(parameters, dryRun=True))
        report = {"document": active[0], "preview": preview, "applied": False}
        if not options.apply:
            print(json.dumps(report, ensure_ascii=False, indent=2))
            return
        arguments = dict(parameters, dryRun=False, expectedRevision=preview["data"]["revision"], operationId=str(uuid.uuid4()))
        # Exclusive creation prevents two concurrent invocations from reserving different IDs for the same demo.
        with INTENT.open("x", encoding="utf-8") as stream:
            json.dump({"arguments": arguments, "preview": preview}, stream, ensure_ascii=False, indent=2)
            stream.flush()
        created = client.call("create_wall_rectangle", arguments)
        write_json(INTENT, {"arguments": arguments, "preview": preview, "result": created})
        report.update({"applied": True, "arguments": arguments, "result": created})
        write_json(REPORT, report)  # Persist the successful creation before any follow-up verification.
        repeated = client.call("create_wall_rectangle", arguments)
        ids = [item["elementId"] for item in created["data"]["elements"]]
        repeated_ids = [item["elementId"] for item in repeated["data"]["elements"]]
        report["retryReturnedSameIds"] = ids == repeated_ids and len(ids) == 4
        report["parameters"] = client.call("get_element_parameters", dict(route, elementIds=ids,
            parameters=["bip:CURVE_ELEM_LENGTH", "bip:WALL_USER_HEIGHT_PARAM", "bip:WALL_BASE_CONSTRAINT"]))
        write_json(REPORT, report)
        print(json.dumps(report, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    run()
