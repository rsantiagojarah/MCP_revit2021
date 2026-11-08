"""Native MCP integration on newly created RFA/RVT files; requires addin >= 1.2.

python scripts/validate_authoring.py --instance INSTANCE_ID
Every run writes a new artifact directory and preserves operation IDs before sending writes.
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


def run(instance):
    folder = ROOT / "artifacts" / ("authoring-" + datetime.datetime.now().strftime("%Y%m%d_%H%M%S"))
    folder.mkdir(parents=True)
    report = {"instanceId": instance, "cases": [], "operations": [], "folder": str(folder)}

    def persist():
        report["summary"] = {s: sum(c["status"] == s for c in report["cases"]) for s in ("passed", "failed")}
        (folder / "results.json").write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8")

    with McpClient(ROOT) as client:
        def read(tool, doc=None, **values):
            args = {"instanceId": instance, **values}
            if doc:
                args["documentId"] = doc
            return client.call(tool, args)["data"]

        def write(tool, doc=None, **values):
            route = {"instanceId": instance, **values}
            if doc:
                route["documentId"] = doc
            preview = client.call(tool, dict(route, dryRun=True))["data"]
            args = dict(route, dryRun=False, operationId=str(uuid.uuid4()))
            if doc:
                args["expectedRevision"] = preview["revision"]
            entry = {"tool": tool, "arguments": args}
            report["operations"].append(entry)
            persist()
            result = client.call(tool, args)
            entry["result"] = result
            persist()
            return result["data"].get("result", result["data"])

        def case(name, action):
            try:
                value = action()
                report["cases"].append({"name": name, "status": "passed", "result": value})
                print("PASS " + name, flush=True)
                persist()
                return value
            except BaseException as exc:
                report["cases"].append({"name": name, "status": "failed", "error": str(exc)})
                persist()
                raise

        def check(condition, message):
            if not condition:
                raise AssertionError(message)
            return {"verified": message}

        def reject(tool, code, doc, **values):
            args = dict(instanceId=instance, documentId=doc, dryRun=True, **values)
            response = client.call_raw(tool, args)
            payload = response.get("structuredContent") or json.loads(response["content"][0]["text"])
            return check(response.get("isError") and payload["error"]["code"] == code, "Expected " + code)

        def reject_write(tool, doc, **values):
            route = dict(instanceId=instance, documentId=doc, **values)
            before = read("list_family_parameters", doc)["parameters"]
            preview = client.call(tool, dict(route, dryRun=True))["data"]
            arguments = dict(route, dryRun=False, expectedRevision=preview["revision"], operationId=str(uuid.uuid4()))
            entry = {"tool": tool, "arguments": arguments, "expectedFailure": True}
            report["operations"].append(entry)
            persist()
            response = client.call_raw(tool, arguments)
            entry["result"] = response
            after = read("list_family_parameters", doc)["parameters"]
            snapshot = lambda parameters: {p["name"]: (p["formula"], p["valueInternal"]) for p in parameters}
            return check(response.get("isError") and snapshot(before) == snapshot(after), "Native failure rolled back all parameter values and formulas")

        info = case("loaded_version", lambda: read("get_application_info"))
        if tuple(map(int, info["addinVersion"].split("."))) < (1, 2, 0, 0):
            raise RuntimeError("Restart a Revit instance with staged addin 1.2 before running this script.")
        templates = case("list_family_templates", lambda: read("list_family_templates", nameContains="Metric Generic Model.rft"))
        template = next(t["path"] for t in templates["templates"] if pathlib.Path(t["path"]).name == "Metric Generic Model.rft")
        family = case("new_family_document", lambda: write("new_family_document", templatePath=template, path=str(folder / "MCP_Parametric_Block.rfa")))
        fid = family["documentId"]
        report["family"] = family
        case("create_family_type", lambda: write("create_family_type", fid, name="Block 1000"))
        for name, datatype in [("MCP_Width", "Length"), ("MCP_Height", "Length"), ("MCP_Material", "Material"), ("MCP_Description", "Text"), ("MCP_Visible", "YesNo")]:
            case("create_family_parameter:" + name, lambda name=name, datatype=datatype: write("create_family_parameter", fid, name=name, dataType=datatype, isInstance=False))
        case("create_shared_family_parameter", lambda: write("create_family_parameter", fid, name="MCP_SharedCode", dataType="Text", isInstance=True, shared=True, guid=str(uuid.uuid4())))
        case("set_family_values", lambda: write("set_family_parameter_values", fid, changes=[{"parameter": "MCP_Width", "value": 1, "unit": "meters"}, {"parameter": "MCP_Height", "value": .8, "unit": "meters"}, {"parameter": "MCP_Description", "value": "Created via MCP"}, {"parameter": "MCP_Visible", "value": True}]))
        case("set_family_formula", lambda: write("set_family_formula", fid, parameter="MCP_Height", formula="MCP_Width * 2"))
        material = case("create_family_material", lambda: write("create_material", fid, name="MCP Concrete", color=[160, 165, 170]))
        # Material operations return materialId; other element creators use elementId.
        mid = material.get("materialId", material.get("elementId"))
        case("set_family_material", lambda: write("set_family_parameter_values", fid, changes=[{"parameter": "MCP_Material", "value": mid}]))
        solid = case("create_family_extrusion", lambda: write("create_family_extrusion", fid, points=[[0, 0, 0], [1, 0, 0], [1, .6, 0], [0, .6, 0]], depth=.8, isSolid=True, materialId=mid))
        eid = solid["elementId"]
        case("associate_height", lambda: write("associate_family_parameter", fid, elementId=eid, parameter="bip:EXTRUSION_END_PARAM", familyParameter="MCP_Height"))
        case("associate_material", lambda: write("associate_family_parameter", fid, elementId=eid, parameter="bip:MATERIAL_ID_PARAM", familyParameter="MCP_Material"))
        view = read("list_views", fid, viewType="FloorPlan")["items"][0]["elementId"]
        planes = []
        for x in [0, 1]:
            planes.append(case("create_reference_plane:" + str(x), lambda x=x: write("create_family_reference_plane", fid, viewId=view, start=[x, -1, 0], end=[x, 2, 0], cutVector=[0, 0, 1], name="MCP X " + str(x))))
        case("create_labeled_dimension", lambda: write("create_family_dimension", fid, viewId=view, start=[0, -1, 0], end=[1, -1, 0], references=[p["reference"] for p in planes], familyParameter="MCP_Width"))
        geometry = read("get_geometry_summary", fid, elementIds=[eid], includeReferences=True)["elements"][0]
        for x, plane in zip([0, 1], planes):
            face = next(f for f in geometry["planarFaces"] if abs(abs(f["normal"][0])-1) < 1e-6 and abs(f["originMeters"][0]-x) < 1e-6)
            case("create_alignment:" + str(x), lambda plane=plane, face=face: write("create_family_alignment", fid, viewId=view, references=[plane["reference"], face["reference"]]))
        case("flex_width", lambda: write("set_family_parameter_values", fid, changes=[{"parameter": "MCP_Width", "value": .75, "unit": "meters"}]))
        geometry = case("flex_geometry", lambda: read("get_geometry_summary", fid, elementIds=[eid]))["elements"][0]
        case("verify_parametric_volume", lambda: check(math.isclose(geometry["volumeCubicMeters"], .75*.6*1.5, rel_tol=1e-6), "Width and formula drive geometry: 0.675 m3"))
        case("list_family_reference_planes", lambda: read("list_family_reference_planes", fid))
        case("list_family_parameters", lambda: read("list_family_parameters", fid))
        case("list_family_types", lambda: read("list_family_types", fid))
        case("reject_wrong_family_unit", lambda: reject("set_family_parameter_values", "INVALID_UNIT", fid, changes=[{"parameter": "MCP_Width", "value": 2, "unit": "autodesk.unit.unit:squareMeters-1.0.1"}]))
        case("remove_formula", lambda: write("set_family_formula", fid, parameter="MCP_Height", formula=""))
        case("restore_formula", lambda: write("set_family_formula", fid, parameter="MCP_Height", formula="MCP_Width * 2"))
        case("reject_cyclic_formula_and_rollback", lambda: reject_write("set_family_formula", fid, parameter="MCP_Width", formula="MCP_Height / 2"))
        # Separate geometry to verify void cutting without changing the parametric block.
        spare = case("create_second_solid", lambda: write("create_family_extrusion", fid, points=[[3,0,0],[4,0,0],[4,1,0],[3,1,0]], depth=1, isSolid=True, materialId=mid))
        void = case("create_void", lambda: write("create_family_extrusion", fid, points=[[3.25,.25,0],[3.75,.25,0],[3.75,.75,0],[3.25,.75,0]], depth=1.5, isSolid=False))
        combined = case("combine_family_forms", lambda: write("combine_family_forms", fid, elementIds=[spare["elementId"], void["elementId"]]))
        geometry = read("get_geometry_summary", fid, elementIds=[combined["elementId"]])["elements"][0]
        case("verify_void_cut", lambda: check(math.isclose(geometry["volumeCubicMeters"], .75, rel_tol=1e-6), "Native void cut gives 0.75 m3"))
        case("save_family", lambda: write("save_document", fid))

        project = case("new_project", lambda: write("new_project", path=str(folder / "MCP_Quantities.rvt")))
        pid = project["documentId"]
        report["project"] = project
        case("reject_family_command_in_project", lambda: reject("create_family_parameter", "FAMILY_DOCUMENT_REQUIRED", pid, name="Invalid", dataType="Text", isInstance=True))
        case("load_authored_family", lambda: write("load_family", pid, path=family["path"]))
        symbol = next(t for t in read("list_types", pid, category="OST_GenericModel")["elements"] if t["className"] == "FamilySymbol")
        level = read("list_levels", pid)["items"][0]["elementId"]
        instances = case("place_authored_family", lambda: write("create_family_instances", pid, symbolId=symbol["elementId"], levelId=level, points=[[0,0,0],[5,0,0]]))
        instance_ids = [e["elementId"] for e in instances["elements"]]
        case("create_project_instance_parameter", lambda: write("create_project_parameter", pid, name="MCP_BudgetCode", dataType="Text", guid=str(uuid.uuid4()), categories=["OST_GenericModel"], isInstance=True))
        case("reject_duplicate_parameter_name", lambda: reject("create_project_parameter", "PARAMETER_NAME_EXISTS", pid, name="MCP_BudgetCode", dataType="Text", guid=str(uuid.uuid4()), categories=["OST_GenericModel"], isInstance=True))
        shared = case("create_shared_parameter", lambda: write("create_shared_parameter", pid, name="MCP_UnitCost", dataType="Number", guid=str(uuid.uuid4())))
        case("bind_type_parameter", lambda: write("bind_project_parameter", pid, parameterId=shared["parameterId"], categories=["OST_GenericModel"], isInstance=False))
        case("preserve_bound_categories", lambda: write("bind_project_parameter", pid, parameterId=shared["parameterId"], categories=["OST_Walls"], isInstance=False))
        case("reject_binding_kind_change", lambda: reject("bind_project_parameter", "BINDING_KIND_CONFLICT", pid, parameterId=shared["parameterId"], categories=["OST_GenericModel"], isInstance=True))
        parameters = case("list_project_parameters", lambda: read("list_project_parameters", pid))
        binding = next(b for b in parameters["bindings"] if b["name"] == "MCP_UnitCost")
        case("verify_binding_preserved", lambda: check(not binding["isInstance"] and len(binding["categories"]) == 2, "Type binding keeps both categories"))
        case("set_new_project_parameters", lambda: write("set_parameters_batch", pid, changes=[{"elementId": instance_ids[0], "parameter": "name:MCP_BudgetCode", "value": "03.01"}, {"elementId": symbol["elementId"], "parameter": "guid:"+shared["guid"], "value": 125.5, "unit":"internal"}]))
        quantities = case("get_material_quantities", lambda: read("get_material_quantities", pid, elementIds=instance_ids, includePaint=True))
        expected_volume = 2 * (.675 + .75)
        total = sum(v["volumeM3"] for v in quantities["pageTotals"])
        case("verify_material_volume", lambda: check(math.isclose(total, expected_volume, rel_tol=1e-6), "2 placed families total 2.85 m3"))
        page = case("quantities_page_one", lambda: read("get_material_quantities", pid, category="OST_GenericModel", limit=1))
        case("quantities_page_two", lambda: read("get_material_quantities", pid, category="OST_GenericModel", limit=1, afterId=page["nextAfterId"], expectedRevision=page["revision"]))
        takeoff = case("create_material_takeoff", lambda: write("create_material_takeoff", pid, category="OST_GenericModel", name="MCP Material Quantities", fields=["bip:MATERIAL_NAME", "bip:MATERIAL_VOLUME", "bip:MATERIAL_AREA"]))
        sid = takeoff["elementId"]
        fields = read("get_schedule_fields", pid, scheduleId=sid)["fields"]
        name_id, volume_id, area_id = [f["fieldId"] for f in fields]
        case("configure_totals_grouping_units", lambda: write("configure_schedule", pid, scheduleId=sid, isItemized=False, showGrandTotal=True, grandTotalTitle="TOTAL MCP", fields=[{"fieldId":volume_id,"totals":True,"heading":"Volume m3","unitId":"autodesk.unit.unit:cubicMeters-1.0.1","accuracy":0.001},{"fieldId":area_id,"totals":True}], sortGroups=[{"fieldId":name_id,"showFooter":True,"showFooterTitle":True}]))
        all_data = case("get_schedule_data", lambda: read("get_schedule_data", pid, scheduleId=sid))
        case("verify_volume_precision", lambda: check(any("2.85" in str(r["cells"]) or "2,85" in str(r["cells"]) for r in all_data["rows"]), "Displayed volume preserves 2.85 m3"))
        case("verify_total_row", lambda: check(any("TOTAL MCP" in str(r["cells"]) for r in all_data["rows"]), "Native schedule contains grand total"))
        case("apply_excluding_material_filter", lambda: write("configure_schedule", pid, scheduleId=sid, filters=[{"fieldId": name_id, "operator":"Equal", "valueKind":"string", "value":"MISSING MATERIAL"}]))
        filtered = case("filtered_schedule_data", lambda: read("get_schedule_data", pid, scheduleId=sid))
        case("verify_filter_excludes_material", lambda: check(not any("MCP Concrete" in str(r["cells"]) for r in filtered["rows"]), "Filtered material rows are absent"))
        case("clear_schedule_filter", lambda: write("configure_schedule", pid, scheduleId=sid, filters=[]))
        case("numeric_volume_filter", lambda: write("configure_schedule", pid, scheduleId=sid, filters=[{"fieldId": volume_id,"operator":"GreaterThan","valueKind":"double","value":1,"unitId":"autodesk.unit.unit:cubicMeters-1.0.1"}]))
        case("clear_numeric_filter", lambda: write("configure_schedule", pid, scheduleId=sid, filters=[]))
        case("takeoff_without_optional_fields", lambda: write("create_material_takeoff", pid, category="OST_GenericModel", name="MCP Empty Takeoff"))
        case("export_material_takeoff_csv", lambda: write("export_schedule_csv", pid, scheduleId=sid, directory=str(folder), name="MaterialQuantities"))
        case("save_project", lambda: write("save_document", pid))
        persist()
        print(str(folder), flush=True)
        print(json.dumps(report["summary"]), flush=True)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--instance", required=True)
    run(parser.parse_args().instance)
