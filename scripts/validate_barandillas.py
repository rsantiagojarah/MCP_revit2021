"""Live validation of F5 (railings and curtain walls). Run by the lead against a disposable model.

  python scripts/validate_barandillas.py --instance ID --document ID --level ID [--out DIR]

Every write is previewed (dryRun) and then applied with a fresh operationId and the preview's
expectedRevision. Cases with a missing type or element are reported as SKIP with the reason.
"""
import argparse
import json
import pathlib
import sys
import time
import uuid

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from mcp_client import McpClient  # noqa: E402

ROOT = pathlib.Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--instance", required=True)
    parser.add_argument("--document", required=True)
    parser.add_argument("--level", required=True, type=int)
    parser.add_argument("--out", default=str(ROOT / "artifacts/native-validation"))
    options = parser.parse_args()
    out = pathlib.Path(options.out)
    out.mkdir(parents=True, exist_ok=True)
    route = {"instanceId": options.instance, "documentId": options.document}
    report = {"route": route, "level": options.level, "cases": []}
    state = {}

    def save():
        (out / "barandillas-results.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")

    with McpClient(ROOT) as client:
        def read(name, **values):
            return client.call(name, dict(route, **values))["data"]

        def apply(name, **values):
            preview = client.call(name, dict(route, **values, dryRun=True))["data"]
            payload = client.call(name, dict(route, **values, dryRun=False, expectedRevision=preview["revision"],
                                             operationId=str(uuid.uuid4())))
            return payload["data"]["result"]

        def case(label, action, skip=None):
            if skip:
                report["cases"].append({"name": label, "status": "SKIP", "reason": skip})
                print("SKIP " + label + ": " + skip, flush=True)
                save()
                return None
            started = time.perf_counter()
            try:
                result = action()
                report["cases"].append({"name": label, "status": "PASS", "ms": round((time.perf_counter() - started) * 1000), "result": result})
                print("PASS " + label, flush=True)
                return result
            except Exception as exc:  # noqa: BLE001
                report["cases"].append({"name": label, "status": "FAIL", "error": str(exc)})
                print("FAIL " + label + ": " + str(exc), flush=True)
                if any(t in str(exc) for t in ("OUTCOME_UNKNOWN", "DEADLINE_EXCEEDED", "REQUEST_TIMEOUT", "timed out")):
                    raise
                return None
            finally:
                save()

        def types(category):
            return read("list_types", category=category, limit=200)["elements"]

        def ids(result):
            return [e["elementId"] for e in result["elements"]]

        railing_type = next((t["elementId"] for t in types("OST_StairsRailing")), None)
        curtain_type = next((t["elementId"] for t in types("OST_Walls")
                             if any(k in (t.get("familyName") or "").lower() for k in ("curtain", "cortina"))), None)
        mullion_type = next((t["elementId"] for t in types("OST_CurtainWallMullions")), None)
        stairs = read("find_elements", category="OST_Stairs", limit=5).get("elements", [])
        # Revit adds default railings when a stair is created; they exist before this script makes any.
        existing_railings = [e["elementId"] for e in read("find_elements", category="OST_StairsRailing", limit=200).get("elements", [])]
        level = options.level

        none_rail = None if railing_type else "No hay tipo de barandilla en el modelo."
        none_curtain = None if curtain_type else "No hay tipo de muro cortina en el modelo."

        def railings():
            path = [{"start": [0, 10, 0], "end": [4, 10, 0]}, {"start": [4, 10, 0], "end": [7, 13, 0], "mid": [6.2, 11, 0]}]
            made = ids(apply("create_railings", railings=[{"path": path, "levelId": level, "typeId": railing_type}], unit="meters"))
            assert len(made) == 1, made
            return made
        case("create_railings (recta + arco, abierta)", railings, none_rail)

        def curtain():
            segments = [{"start": [0, 20, 0], "end": [6, 20, 0]}, {"start": [10, 20, 0], "end": [16, 26, 0], "mid": [14.6, 21.4, 0]}]
            made = ids(apply("create_curtain_walls", segments=segments, levelId=level, wallTypeId=curtain_type, height=3.0, unit="meters"))
            assert len(made) == 2, made
            state["straight"], state["arc"] = made
            return made
        case("create_curtain_walls (recto y curvo)", curtain, none_curtain)
        have_walls = "straight" in state
        skip_walls = none_curtain or (None if have_walls else "create_curtain_walls fallo.")

        def lines():
            out_ids = {}
            for key in ("straight", "arc"):
                apply("add_curtain_grid_lines", wallId=state[key], horizontalOffsets=[1.0, 2.0], verticalOffsets=[1.5, 3.0], unit="meters")
                grid = read("get_curtain_grid", wallId=state[key], unit="meters")
                everything = grid["uGridLines"] + grid["vGridLines"]
                horizontal = sorted(round(g["position"], 3) for g in everything if g["orientation"] == "horizontal")
                vertical = sorted(round(g["position"], 3) for g in everything if g["orientation"] == "vertical")
                assert all(h in horizontal for h in (1.0, 2.0)), horizontal
                assert all(any(abs(v - w) < 0.01 for v in vertical) for w in (1.5, 3.0)), vertical
                out_ids[key] = {"horizontal": horizontal, "vertical": vertical}
            return out_ids
        case("add_curtain_grid_lines + get_curtain_grid (ambas direcciones, recto y arco)", lines, skip_walls)

        def out_of_range():
            try:
                apply("add_curtain_grid_lines", wallId=state["straight"], horizontalOffsets=[99.0], unit="meters")
            except RuntimeError as exc:
                assert "OFFSET_OUT_OF_RANGE" in str(exc), str(exc)
                return str(exc)
            raise AssertionError("un offset fuera del muro fue aceptado")
        case("add_curtain_grid_lines rechaza offsets fuera del muro", out_of_range, skip_walls)

        def mullions():
            made = apply("add_mullions", wallId=state["straight"], mullionTypeId=mullion_type)
            grid = read("get_curtain_grid", wallId=state["straight"])
            assert made["count"] > 0 and set(made["mullionIds"]) <= set(grid["mullionIds"]), (made, grid["mullionIds"])
            return made
        case("add_mullions (todas las lineas) verificado con get_curtain_grid", mullions,
             skip_walls or (None if mullion_type else "No hay tipo de montante en el modelo."))

        def stair_railings():
            stair = stairs[0]["elementId"]
            if existing_railings:
                # A stair that already has railings must be refused, never duplicated.
                try:
                    apply("create_stair_railings", stairsIds=[stair], typeId=railing_type, placement="Treads")
                    raise AssertionError("se duplicaron barandillas en una escalera que ya las tenia")
                except AssertionError:
                    raise
                except Exception as exc:  # noqa: BLE001 - the server error carries the code
                    if "NO_VALID_HOST" not in str(exc):
                        raise
                apply("delete_elements", elementIds=existing_railings)
            made = apply("create_stair_railings", stairsIds=[stair], typeId=railing_type, placement="Treads")
            created = made.get("elements", {}).get("elements", [])  # {elements: {elements: [...]}, skipped}
            if len(created) < 1:
                raise AssertionError("no se informaron barandillas creadas: " + json.dumps(made)[:300])
            return made
        case("create_stair_railings", stair_railings,
             none_rail or (None if stairs else "No hay escaleras en el modelo."))

    summary = {s: sum(1 for c in report["cases"] if c["status"] == s) for s in ("PASS", "FAIL", "SKIP")}
    report["summary"] = summary
    save()
    print("PASS={PASS} FAIL={FAIL} SKIP={SKIP}".format(**summary))
    return 1 if summary["FAIL"] else 0


if __name__ == "__main__":
    sys.exit(main())
