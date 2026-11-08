"""Exercise the expanded MCP against the dedicated RVT in artifacts/native-validation/context.json."""
import json
import pathlib
import sys
import time
import uuid

from mcp_client import McpClient
from create_demo import write_json

ROOT = pathlib.Path(__file__).resolve().parents[1]
FOLDER = ROOT / "artifacts/native-validation"
REPORT = FOLDER / "extended-results.json"


def run():
    context = json.loads((FOLDER / "context.json").read_text(encoding="utf-8"))
    route = {"instanceId": context["instance"]["instanceId"], "documentId": context["document"]["documentId"]}
    if not pathlib.Path(context["document"]["path"]).resolve().is_relative_to(FOLDER.resolve()):
        raise RuntimeError("Only the dedicated validation model is permitted.")
    report = {"context": context, "cases": [], "operations": []}
    with McpClient(ROOT) as client:
        def read(name, **values):
            return client.call(name, dict(route, **values))["data"]

        def apply(operation, **values):
            preview = client.call(operation, dict(route, **values, dryRun=True))["data"]
            arguments = dict(route, **values, dryRun=False, expectedRevision=preview["revision"], operationId=str(uuid.uuid4()))
            report["operations"].append({"tool": operation, "arguments": arguments})
            write_json(REPORT, report)
            payload = client.call(operation, arguments)
            report["operations"][-1]["result"] = payload
            write_json(REPORT, report)
            return payload["data"].get("result", payload["data"])

        def case(label, action, *, prerequisite=True):
            if not prerequisite:
                report["cases"].append({"name": label, "status": "skipped", "reason": "Required family/type/result unavailable in this test template."})
                write_json(REPORT, report)
                print("SKIP " + label, flush=True)
                return None
            started = time.perf_counter()
            try:
                result = action()
                report["cases"].append({"name": label, "status": "passed", "elapsedMs": round((time.perf_counter() - started) * 1000, 2), "result": result})
                write_json(REPORT, report)
                print("PASS " + label, flush=True)
                return result
            except Exception as exc:
                report["cases"].append({"name": label, "status": "failed", "error": str(exc)})
                write_json(REPORT, report)
                print("FAIL " + label + ": " + str(exc), flush=True)
                if any(term in str(exc) for term in ("OUTCOME_UNKNOWN", "DEADLINE_EXCEEDED", "REQUEST_TIMEOUT", "timed out")):
                    raise  # An uncertain write must be resolved before any dependent operation.
                return None

        def element_ids(result):
            return [element["elementId"] for element in result["elements"]] if result else []

        def types(category):
            return read("list_types", category=category, limit=200)["elements"]

        def first_type(category, class_name=None):
            values = types(category)
            if class_name:
                values = [item for item in values if item.get("className") == class_name]
            return values[0]["elementId"] if values else None

        for name in ("get_active_view", "get_units", "list_categories", "list_levels", "list_grids", "list_views", "list_sheets", "list_families", "list_materials", "list_links", "list_worksets", "list_rooms", "list_spaces", "list_electrical_circuits", "get_warnings"):
            case(name, lambda name=name: read(name))
        levels = read("list_levels")["items"]
        bottom = min(levels, key=lambda level: abs(level["elevation"]))["elementId"]
        wall_types = types("OST_Walls")
        wall_type = next(t["elementId"] for t in wall_types if t.get("familyName", "") in ("Muro básico", "Basic Wall") and "20" in t["name"])
        plan_views = read("list_views", viewType="FloorPlan")["items"]
        plan = next(v["elementId"] for v in plan_views if v.get("levelId") == bottom)
        room = case("create_wall_rectangle", lambda: apply("create_wall_rectangle", levelId=bottom, wallTypeId=wall_type, width=4, depth=3, height=2.7, unit="meters", showElements=False))
        walls = element_ids(room)
        if len(walls) != 4:
            raise RuntimeError("The basic test rectangle must succeed before the remaining modeling tests.")
        case("get_element_details", lambda: read("get_element_details", elementIds=walls))
        case("list_element_parameters", lambda: read("list_element_parameters", elementIds=walls[:1]))
        case("get_geometry_summary", lambda: read("get_geometry_summary", elementIds=walls[:1], includeReferences=True))
        case("set_selection", lambda: apply("set_selection", elementIds=walls))
        case("show_elements", lambda: apply("show_elements", elementIds=walls))
        top_level = case("create_levels", lambda: apply("create_levels", levels=[{"name": "MCP Level 3m", "elevation": 3}], unit="meters"))
        top = element_ids(top_level)[0] if top_level else None
        if top:
            case("rename_elements", lambda: apply("rename_elements", changes=[{"elementId": top, "name": "MCP Upper Level"}]))
        grids = case("create_grids", lambda: apply("create_grids", segments=[{"start": [-2, -4, 0], "end": [-2, 7, 0]}, {"start": [6, -4, 0], "end": [6, 7, 0]}], names=["MCP-A", "MCP-B"], unit="meters"))
        grid_ids = element_ids(grids)
        if grid_ids:
            grid_refs = read("get_element_details", elementIds=grid_ids)["elements"]
            case("create_dimension", lambda: apply("create_dimension", viewId=plan, start=[-2, -3, 0], end=[6, -3, 0], references=[g["reference"] for g in grid_refs], unit="meters"))
        duplicate = case("duplicate_type", lambda: apply("duplicate_type", typeId=wall_type, name="MCP Wall Test"))
        if duplicate:
            case("change_element_type", lambda: apply("change_element_type", elementIds=[walls[0]], typeId=duplicate["elementId"]))
        case("create_walls", lambda: apply("create_walls", segments=[{"start": [8, 8, 0], "end": [12, 8, 0]}], levelId=bottom, wallTypeId=wall_type, height=2.7, unit="meters"))
        floor_type = first_type("OST_Floors")
        case("create_floor", lambda: apply("create_floor", levelId=bottom, typeId=floor_type, points=[[0,0,0],[4,0,0],[4,3,0],[0,3,0]], unit="meters"), prerequisite=bool(floor_type))
        roof_type = first_type("OST_Roofs")
        case("create_roof", lambda: apply("create_roof", levelId=top, typeId=roof_type, points=[[0,0,0],[4,0,0],[4,3,0],[0,3,0]], slopeDegrees=0, unit="meters"), prerequisite=bool(top and roof_type))
        spatial_rooms = case("create_rooms", lambda: apply("create_rooms", levelId=bottom, points=[[2,1.5,0]], names=["MCP Test Room"], numbers=["MCP-01"], unit="meters"))
        spatial_spaces = case("create_spaces", lambda: apply("create_spaces", levelId=bottom, points=[[2,1.5,0]], names=["MCP Test Space"], numbers=["MCP-S01"], unit="meters"))
        for kind, spatial in (("room", spatial_rooms), ("space", spatial_spaces)):
            case("create_" + kind + "_tag", lambda kind=kind, spatial=spatial: apply("create_" + kind + "_tag", viewId=plan,
                elementId=element_ids(spatial)[0], point=[2,1.5,0], unit="meters"), prerequisite=bool(spatial))
        for category, label, host, point, structural in (
            ("OST_Doors", "create_family_instances:door", walls[0], [2,0,0], "NonStructural"),
            ("OST_Windows", "create_family_instances:window", walls[1], [4,1.5,1], "NonStructural"),
            ("OST_StructuralColumns", "create_family_instances:column", None, [8,0,0], "Column"),
            ("OST_StructuralFoundation", "create_family_instances:footing", None, [8,0,0], "Footing"),
        ):
            symbol = first_type(category, "FamilySymbol")
            values = dict(symbolId=symbol, levelId=bottom, points=[point], structuralType=structural, unit="meters")
            if host: values["hostId"] = host
            case(label, lambda values=values: apply("create_family_instances", **values), prerequisite=bool(symbol))
        beam_type = first_type("OST_StructuralFraming")
        case("create_beams", lambda: apply("create_beams", symbolId=beam_type, levelId=bottom, segments=[{"start":[8,0,3],"end":[12,0,3]}], unit="meters"), prerequisite=bool(beam_type))
        foundation_type = first_type("OST_StructuralFoundation", "WallFoundationType")
        case("create_wall_foundations", lambda: apply("create_wall_foundations", elementIds=[walls[3]], typeId=foundation_type), prerequisite=bool(foundation_type))
        case("create_wall_opening", lambda: apply("create_wall_opening", wallId=walls[2], corner1=[1,3,.5], corner2=[2,3,1.5], unit="meters"))
        lines = case("create_model_lines", lambda: apply("create_model_lines", segments=[{"start":[10,0,0],"end":[12,0,0]},{"start":[10,1,0],"end":[12,1,0]}], unit="meters"))
        case("create_detail_lines", lambda: apply("create_detail_lines", viewId=plan, segments=[{"start":[-1,-1,0],"end":[5,-1,0]}], unit="meters"))
        group = case("create_group", lambda: apply("create_group", elementIds=element_ids(lines), name="MCP Test Group"), prerequisite=bool(lines))
        case("ungroup", lambda: apply("ungroup", groupId=group["elementId"]), prerequisite=bool(group))
        copy = case("copy_elements", lambda: apply("copy_elements", elementIds=[walls[3]], translation=[-8,0,0], unit="meters"))
        copied_ids = element_ids(copy)
        if copied_ids:
            case("set_pinned:true", lambda: apply("set_pinned", elementIds=copied_ids, pinned=True))
            case("set_pinned:false", lambda: apply("set_pinned", elementIds=copied_ids, pinned=False))
            case("move_elements", lambda: apply("move_elements", elementIds=copied_ids, translation=[-1,0,0], unit="meters"))
            case("rotate_elements", lambda: apply("rotate_elements", elementIds=copied_ids, axisStart=[-9,0,0], axisEnd=[-9,0,1], angleDegrees=90, unit="meters"))
            mirrored = case("mirror_elements", lambda: apply("mirror_elements", elementIds=copied_ids, planeOrigin=[-20,0,0], planeNormal=[1,0,0], copy=True, unit="meters"))
            case("delete_elements", lambda: apply("delete_elements", elementIds=element_ids(mirrored)), prerequisite=bool(mirrored))
        material = case("create_material", lambda: apply("create_material", name="MCP Test Red", color=[220,30,30], transparency=0, materialClass="MCP"))
        case("configure_material", lambda: apply("configure_material", materialId=material["elementId"], color=[30,100,220], transparency=10), prerequisite=bool(material))
        case("create_straight_stairs", lambda: apply("create_straight_stairs", bottomLevelId=bottom, topLevelId=top, start=[15,0,0], direction=[1,0,0], width=1.2, unit="meters"), prerequisite=bool(top))
        plan_created = case("create_plan_view", lambda: apply("create_plan_view", levelId=top, kind="plan", name="MCP Upper Plan"), prerequisite=bool(top))
        view3d = case("create_3d_view", lambda: apply("create_3d_view", name="MCP Test 3D"))
        section = case("create_section_view", lambda: apply("create_section_view", origin=[2,-1,0], direction=[0,1,0], width=8, height=5, depth=7, name="MCP Test Section", unit="meters"))
        duplicated_view = case("duplicate_view", lambda: apply("duplicate_view", viewId=plan, option="WithDetailing", name="MCP Duplicated Plan"))
        if duplicated_view:
            case("configure_view", lambda: apply("configure_view", viewId=duplicated_view["elementId"], scale=100, detailLevel="Fine", displayStyle="HLR"))
            case("hide_elements_in_view:hide", lambda: apply("hide_elements_in_view", viewId=duplicated_view["elementId"], elementIds=[walls[0]], hide=True))
            case("hide_elements_in_view:unhide", lambda: apply("hide_elements_in_view", viewId=duplicated_view["elementId"], elementIds=[walls[0]], hide=False))
            case("override_element_graphics", lambda: apply("override_element_graphics", viewId=duplicated_view["elementId"], elementIds=walls, color=[255,40,40], transparency=15))
        case("create_text_note", lambda: apply("create_text_note", viewId=plan, point=[0,-2,0], text="MCP Revit 2021 integration test", unit="meters"))
        case("create_tag", lambda: apply("create_tag", viewId=plan, elementId=walls[0], point=[2,-.5,0], leader=True, unit="meters"))
        sheet = case("create_sheet", lambda: apply("create_sheet", name="MCP Test Sheet", number="MCP-001"))
        if sheet and duplicated_view:
            case("place_view_on_sheet", lambda: apply("place_view_on_sheet", sheetId=sheet["elementId"], viewId=duplicated_view["elementId"], point=[.3,.2,0], unit="meters"))
        schedule = case("create_schedule", lambda: apply("create_schedule", category="OST_Walls", name="MCP Wall Schedule", fields=["bip:ALL_MODEL_MARK"]))
        if schedule:
            case("get_schedule_fields", lambda: read("get_schedule_fields", scheduleId=schedule["elementId"]))
            field_options = read("get_schedule_fields", scheduleId=schedule["elementId"])["available"]
            instance_comments = next(f for f in field_options if f["parameterId"] == -1010106 and f["fieldType"] == "Instance")
            case("add_schedule_fields", lambda: apply("add_schedule_fields", scheduleId=schedule["elementId"], fields=["name:"+instance_comments["name"]]))
            if sheet:
                case("place_schedule_on_sheet", lambda: apply("place_view_on_sheet", sheetId=sheet["elementId"], viewId=schedule["elementId"], point=[.6,.2,0], unit="meters"))
        for kind, tool in (("pipe","create_pipes"),("duct","create_ducts"),("cable_tray","create_cable_trays"),("conduit","create_conduits")):
            definitions = case("list_mep_types:"+kind, lambda kind=kind: read("list_mep_types", kind=kind))
            if not definitions or not definitions["types"] or kind in ("pipe","duct") and not definitions["systems"]:
                case(tool, lambda: None, prerequisite=False)
                continue
            values = dict(typeId=definitions["types"][0]["elementId"], levelId=bottom, unit="meters",
                segments=[{"start":[25,0,1],"end":[28,0,1]}])
            if kind in ("pipe","duct"): values["systemTypeId"] = definitions["systems"][0]["elementId"]
            if kind in ("pipe","conduit"): values["diameter"] = .05
            created = case(tool, lambda tool=tool, values=values: apply(tool, **values))
            if created: case("get_connectors:"+kind, lambda created=created: read("get_connectors", elementIds=element_ids(created)))
        pipe_definitions = read("list_mep_types", kind="pipe")
        fitting_type = next((t for t in pipe_definitions["types"] if any(i > 0 for i in t.get("routingRules", {}).get("Unions", []))), None)
        if fitting_type and pipe_definitions["systems"]:
            def fixture(y):
                values = apply("create_pipes", typeId=fitting_type["elementId"], systemTypeId=pipe_definitions["systems"][0]["elementId"],
                    levelId=bottom, diameter=.05, unit="meters", segments=[{"start":[25,y,1],"end":[28,y,1]},{"start":[28,y,1],"end":[31,y,1]}])
                connector_rows = read("get_connectors", elementIds=element_ids(values))["elements"]
                endpoints = []
                for row in connector_rows:
                    connector = min(row["connectors"], key=lambda c: sum((a-b)**2 for a,b in zip(c["origin"],[28,y,1])))
                    endpoints.append({"elementId":row["elementId"],"connectorId":connector["connectorId"]})
                return endpoints
            union_endpoints = case("mep_union_fixture", lambda: fixture(6))
            case("create_mep_fitting", lambda: apply("create_mep_fitting", kind="union", connectors=union_endpoints), prerequisite=bool(union_endpoints))
            direct_endpoints = case("mep_connection_fixture", lambda: fixture(9))
            case("connect_connectors", lambda: apply("connect_connectors", a=direct_endpoints[0], b=direct_endpoints[1]), prerequisite=bool(direct_endpoints))
        else:
            case("create_mep_fitting", lambda: None, prerequisite=False)
            case("connect_connectors", lambda: None, prerequisite=False)
        circuit_symbol = first_type("OST_ElectricalFixtures", "FamilySymbol")
        devices = case("electrical_device_fixture", lambda: apply("create_family_instances", symbolId=circuit_symbol, levelId=bottom,
            points=[[30,15,0],[31,15,0]], unit="meters"), prerequisite=bool(circuit_symbol))
        case("create_electrical_circuit", lambda: apply("create_electrical_circuit", elementIds=element_ids(devices), systemType="PowerCircuit"), prerequisite=bool(devices))
        family = pathlib.Path(r"C:\ProgramData\Autodesk\RVT 2021\Libraries\Spanish\Prefabricado estructural\Ventana gráfica.rfa")
        case("load_family", lambda: apply("load_family", path=str(family)), prerequisite=family.exists())
        if view3d:
            case("set_active_view", lambda: apply("set_active_view", viewId=view3d["elementId"]))
            case("configure_3d_section_box", lambda: apply("configure_view", viewId=view3d["elementId"], sectionMin=[-3,-4,-1], sectionMax=[8,8,5], unit="meters"))
        for fmt in ("dwg", "ifc", "image", "schedule_csv"):
            values = dict(directory=str(FOLDER / "exports"), name="mcp_"+fmt)
            if fmt in ("dwg","image"): values["viewIds"] = [view3d["elementId"]] if view3d else [plan]
            if fmt == "image": values["pixelSize"] = 1000
            if fmt == "schedule_csv":
                if not schedule:
                    case("export_"+fmt, lambda: None, prerequisite=False); continue
                values["scheduleId"] = schedule["elementId"]
            case("export_"+fmt, lambda fmt=fmt, values=values: apply("export_"+fmt, **values))
        case("save_document", lambda: apply("save_document"))
        # Closing is tested only on this saved scratch model after activating another scratch document.
        new_args = {"instanceId":route["instanceId"], "path":str(FOLDER / ("Lifecycle_"+uuid.uuid4().hex[:8]+".rvt")), "dryRun":False,"operationId":str(uuid.uuid4())}
        lifecycle = case("new_project:lifecycle", lambda: client.call("new_project", new_args)["data"]["result"])
        if lifecycle:
            case("close_document:inactive_scratch", lambda: apply("close_document", saveChanges=False))
            reopened = case("open_document:saved_scratch", lambda: client.call("open_document", {
                "instanceId":route["instanceId"], "path":context["document"]["path"],"dryRun":False,"operationId":str(uuid.uuid4())})["data"]["result"])
            if reopened:
                route["documentId"] = reopened["documentId"]
                context["document"] = reopened
                write_json(FOLDER / "context.json", context)
        case("synchronize_with_central", lambda: None, prerequisite=False)
        report["summary"] = {status: sum(c["status"] == status for c in report["cases"]) for status in ("passed","failed","skipped")}
        write_json(REPORT, report)
        print(json.dumps(report["summary"]), flush=True)
        if report["summary"]["failed"]:
            raise RuntimeError("Native validation failed; inspect " + str(REPORT))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    run()
