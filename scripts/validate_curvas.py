"""Live validation of arc support in modeling (F1). Usage:
python scripts/validate_curvas.py --instance ID --document ID --level ID [--out DIR]
Use a disposable document: it creates elements. Every write does dryRun then apply."""
import argparse
import json
import pathlib
import uuid

from mcp_client import McpClient

ROOT = pathlib.Path(__file__).resolve().parents[1]
ARC = {"start": [0, 0, 0], "end": [10, 0, 0], "mid": [5, 4, 0]}  # meters; chord 10 m, rise 4 m


def find_all(value, key):
    """Every value stored under key anywhere inside nested dicts/lists."""
    found = []
    if isinstance(value, dict):
        for k, v in value.items():
            if k == key:
                found.append(v)
            found.extend(find_all(v, key))
    elif isinstance(value, list):
        for item in value:
            found.extend(find_all(item, key))
    return found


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
    report = {"cases": []}
    totals = {"PASS": 0, "FAIL": 0, "SKIP": 0}

    def record(status, name, detail=""):
        totals[status] += 1
        report["cases"].append({"name": name, "status": status, "detail": detail})
        print(f"{status} {name}" + (f": {detail}" if detail else ""), flush=True)
        (out / "curvas-results.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")

    with McpClient(ROOT) as client:
        def read(name, **values):
            return client.call(name, dict(route, **values))["data"]

        def apply(tool, **values):
            preview = client.call(tool, dict(route, **values, dryRun=True))["data"]
            kinds = find_all(preview.get("plan", {}), "kind")
            result = client.call(tool, dict(route, **values, dryRun=False, expectedRevision=preview["revision"], operationId=str(uuid.uuid4())))["data"]
            return kinds, result.get("result", result)

        def types(category):
            return read("list_types", category=category, limit=200)["elements"]

        def first(category, class_name=None):
            items = [t for t in types(category) if not class_name or t.get("className") == class_name]
            return items[0]["elementId"] if items else None

        def ids(result):
            return [e["elementId"] for e in result.get("elements", [result])]

        def case(name, action, prerequisite=True, reason="tipo no disponible"):
            if not prerequisite:
                return record("SKIP", name, reason)
            try:
                action()
                record("PASS", name)
            except Exception as exc:  # noqa: BLE001 - report and continue
                record("FAIL", name, str(exc))

        def expect(condition, message):
            if not condition:
                raise AssertionError(message)

        def details(element_id):
            return read("get_element_details", elementIds=[element_id])

        level = options.level
        def basic_wall_type():
            # Curtain and stacked walls are rejected by create_walls; pick a basic wall type.
            skip = ("curtain", "cortina", "storefront", "stacked", "apilado")
            for t in types("OST_Walls"):
                label = ((t.get("name") or "") + " " + (t.get("familyName") or "")).lower()
                if t.get("className") == "WallType" and not any(word in label for word in skip):
                    return t["elementId"]
            return None

        wall_type = basic_wall_type()
        floor_type = first("OST_Floors", "FloorType")
        roof_type = first("OST_Roofs", "RoofType")
        beam_symbol = first("OST_StructuralFraming", "FamilySymbol")
        segments = [ARC, {"start": [10, 0, 0], "end": [10, -5, 0]}]
        boundary = [{"start": [20, 0, 0], "end": [30, 0, 0], "mid": [25, -3, 0]},
                    {"start": [30, 0, 0], "end": [20, 0, 0]}]

        def arc_wall():
            kinds, result = apply("create_walls", segments=segments[:1], levelId=level, wallTypeId=wall_type, height=3, unit="meters")
            expect("arc" in kinds, "el plan no declara arco: " + str(kinds))
            data = details(ids(result)[0])
            expect("Arc" in json.dumps(data), "la ubicacion del muro no es Arc")
        case("create_walls arco", arc_wall, wall_type is not None)

        def arc_beam():
            kinds, result = apply("create_beams", segments=[{"start": [0, 10, 0], "end": [10, 10, 0], "mid": [5, 13, 0]}], symbolId=beam_symbol, levelId=level, unit="meters")
            expect("arc" in kinds, "el plan no declara arco")
            expect("Arc" in json.dumps(details(ids(result)[0])), "la viga no es Arc")
        case("create_beams arco", arc_beam, beam_symbol is not None, "sin familia de estructura basada en linea")

        def arc_grid():
            kinds, result = apply("create_grids", segments=[{"start": [0, 20, 0], "end": [10, 20, 0], "mid": [5, 24, 0]}], names=["ARC-" + uuid.uuid4().hex[:6]], unit="meters")
            expect("arc" in kinds, "el plan no declara arco")
            grids = read("list_grids")
            expect(ids(result)[0] in [g["elementId"] for g in grids.get("items", [])], "el eje no aparece en list_grids")
        case("create_grids arco", arc_grid)

        def arc_floor():
            kinds, result = apply("create_floor", boundary=boundary, levelId=level, typeId=floor_type, unit="meters")
            expect("arc" in kinds, "el plan no declara arco")
            box = details(ids(result)[0])
            expect("boundingBox" in json.dumps(box), "sin bounding box")
        case("create_floor boundary con arco", arc_floor, floor_type is not None)

        def arc_roof():
            moved = [{"start": [40, 0, 0], "end": [50, 0, 0], "mid": [45, -3, 0]}, {"start": [50, 0, 0], "end": [40, 0, 0]}]
            kinds, result = apply("create_roof", boundary=moved, levelId=level, typeId=roof_type, slopeDegrees=15, unit="meters")
            expect("arc" in kinds, "el plan no declara arco")
            expect(len(ids(result)) == 1, "no se creo la cubierta")
        case("create_roof boundary con arco y pendiente", arc_roof, roof_type is not None)

        def both_forms_rejected():
            try:
                client.call("create_floor", dict(route, boundary=boundary, points=[[0, 0, 0], [1, 0, 0], [1, 1, 0]], levelId=level, typeId=floor_type, unit="meters", dryRun=True))
            except RuntimeError:
                return
            raise AssertionError("points + boundary deberia rechazarse")
        case("create_floor points y boundary a la vez", both_forms_rejected, floor_type is not None)

        def model_line():
            kinds, result = apply("create_model_lines", segments=[{"start": [0, 30, 0], "end": [10, 30, 0], "mid": [5, 34, 0]}], unit="meters")
            expect("arc" in kinds, "el plan no declara arco")
            expect(len(ids(result)) == 1, "no se creo la linea de modelo")
        case("create_model_lines arco", model_line)

    print(f"RESUMEN PASS={totals['PASS']} FAIL={totals['FAIL']} SKIP={totals['SKIP']}")
    return 1 if totals["FAIL"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
