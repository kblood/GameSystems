"""Build weapon GLBs from the design modules in scripts/bpy/weapons/designs/.

    C:/Tools/Blender/blender.exe -b --factory-startup -P scripts/bpy/weapons/build.py -- --only kestrel,pipit
    ... -- --only corvid --views three-quarter,side --samples 48       (previews into export/weapons/previews)
    ... -- --only corvid --look-target docs/evidence                   (renders only, no export: visual gate step 1)

Each design module defines SPEC (or SPECS, a list) and build(L) (or build_<id>(L)); optionally build_lod1(L) for an
authored LOD1 instead of decimation, and build_lod2(L) for an authored far LOD2 (<id>_lod2.glb). Weapons without an
authored LOD2 get one from tools/blender/weapons/make_lod2.py (palette atlas, one material). Meshes with obj["keep_uvs"] = True keep their UVs (textured imports).
Each design module defines SPEC and build(L):
    SPEC = {"id": "kestrel", "name": "Kestrel Service", "kind": "firearm" | "melee" | "throwable" | "attachments",
            "budget": 12000, "hands": 2, "pistol": True, "magazine": True, "lod1_ratio": 0.32,
            "file": "kestrel.glb" (optional; default <id>.glb), "lod1": "kestrel_lod1.glb" (optional)}
Outputs: export/weapons/<file>, export/weapons/<lod1>, src/weapons/<id>.blend, export/weapons/reports/<id>.json and the
previews. Then run `node extensions/weapons/tools/collect-reports.mjs` to rebuild export/weapons/validation.json.
The exit code is 1 when any design fails its budget or the W1 socket checklist.
"""
import argparse
import importlib.util
import json
import sys
import traceback
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import wlib as L  # noqa: E402

parser = argparse.ArgumentParser()
parser.add_argument("--only", default="", help="comma-separated design ids (default: all)")
parser.add_argument("--no-render", action="store_true")
parser.add_argument("--no-blend", action="store_true")
parser.add_argument("--views", default="three-quarter,side")
parser.add_argument("--samples", type=int, default=32)
parser.add_argument("--resolution", default="1280x768", help="preview size, e.g. 960x576 for committed evidence")
parser.add_argument("--look-target", default="", help="render only, into this directory (relative to the repo)")
ARGS = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
ONLY = {name for name in ARGS.only.split(",") if name}
RES = tuple(int(v) for v in ARGS.resolution.lower().split("x"))


def restore_socket_names(path):
    """Blender keeps object names unique, so the second attachment's attach_muzzle exports as attach_muzzle.001. The
    runtime looks sockets up by exact name inside each att_ root, so strip Blender's .NNN suffix from attach_ nodes."""
    import re
    import struct
    data = Path(path).read_bytes()
    length = struct.unpack_from("<I", data, 12)[0]
    doc = json.loads(data[20:20 + length])
    for node in doc.get("nodes", []):
        if node.get("name", "").startswith("attach_"):
            node["name"] = re.sub(r"\.\d{3}$", "", node["name"])
    text = json.dumps(doc, separators=(",", ":")).encode()
    text += b" " * (-len(text) % 4)
    rest = data[20 + length:]
    Path(path).write_bytes(struct.pack("<4sII", b"glTF", 2, 12 + 8 + len(text) + len(rest)) +
                           struct.pack("<II", len(text), 0x4E4F534A) + text + rest)


def load(path):
    spec = importlib.util.spec_from_file_location(f"weapon_design_{path.stem}", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


failed = []
for path in sorted((HERE / "designs").glob("*.py")):
    if path.stem.startswith("_"):
        continue
    module = load(path)
    specs = getattr(module, "SPECS", None) or [module.SPEC]
    for spec in specs:
        weapon_id = spec["id"]
        if ONLY and weapon_id not in ONLY:
            continue
        try:
            L.prepare()
            L.begin(weapon_id if spec["kind"] != "attachments" else "attachment_library",
                    {"original_asset_name": spec["name"], "licence": spec.get("licence", "MIT")})
            builder = getattr(module, "build_" + weapon_id, None) or module.build
            builder(L)
            L.consolidate()
            L.strip_uvs()
            views = [v for v in ARGS.views.split(",") if v]
            if ARGS.look_target:
                for view in views:
                    L.render_preview(L.REPO / ARGS.look_target / f"{weapon_id}_{view}.png", view, ARGS.samples, RES)
                print("WEAPON_LOOK_TARGET " + weapon_id, flush=True)
                continue
            if spec["kind"] == "attachments":
                # The library root is a grouping node only; each att_<id> is a direct child and exports as its own root.
                library = bpy_root = L.MODEL_ROOT
                for child in list(library.children):
                    world = child.matrix_world.copy()
                    child.parent = None
                    child.matrix_world = world
                import bpy  # noqa: E402
                bpy.data.objects.remove(bpy_root, do_unlink=True)
            if not ARGS.no_blend:
                L.save_blend(L.BLENDS / f"{weapon_id}.blend")
            file = spec.get("file", f"{weapon_id}.glb")
            lod0 = L.export_glb(L.EXPORT / file)
            roots = None
            if spec["kind"] == "attachments":
                restore_socket_names(lod0)
                import bpy  # noqa: E402
                roots = [o.name for o in bpy.context.scene.objects if o.parent is None and o.name.startswith("att_")]
            report0 = L.inspect(lod0, spec.get("budget"), roots)
            problems = list(report0["problems"])
            if spec["kind"] in ("firearm", "melee", "throwable"):
                problems += L.check_w1(report0, spec["kind"], spec.get("hands", 2), spec.get("pistol", False), spec.get("magazine", True))
            if not ARGS.no_render:
                for view in views:
                    L.render_preview(L.PREVIEWS / f"{weapon_id}_{view}.png", view, ARGS.samples, RES)
            report = {"id": weapon_id, "name": spec["name"], "kind": spec["kind"], "source": f"scripts/bpy/weapons/designs/{path.name}",
                      "blend": None if ARGS.no_blend else f"src/weapons/{weapon_id}.blend", "lod0": report0}
            if spec["kind"] != "attachments":
                lod1_builder = getattr(module, "build_lod1_" + weapon_id, None) or getattr(module, "build_lod1", None)
                if lod1_builder:
                    # An authored low-detail model (for example BladeArena's *_low.glb) instead of decimation.
                    L.prepare()
                    L.begin(weapon_id, {"original_asset_name": spec["name"], "lod": 1})
                    lod1_builder(L)
                    L.consolidate()
                    L.strip_uvs()
                else:
                    L.make_lod1(spec.get("lod1_ratio", .32))
                lod1 = L.export_glb(L.EXPORT / spec.get("lod1", f"{weapon_id}_lod1.glb"))
                report["lod1"] = L.inspect(lod1, None)
                report["lod1"].pop("positions", None)
                lod2_builder = getattr(module, "build_lod2_" + weapon_id, None) or getattr(module, "build_lod2", None)
                if lod2_builder:
                    # An authored far LOD (one material, ~300 triangles), e.g. the blade generator's <id>_lod2.glb.
                    L.prepare()
                    L.begin(weapon_id, {"original_asset_name": spec["name"], "lod": 2, "licence": spec.get("licence", "MIT")})
                    lod2_builder(L)
                    L.consolidate()
                    L.strip_uvs()
                    lod2 = L.export_glb(L.EXPORT / spec.get("lod2", f"{weapon_id}_lod2.glb"))
                    report["lod2"] = L.inspect(lod2, None)
                    report["lod2"].pop("positions", None)
            report["problems"] = problems
            L.write_report(weapon_id, report)
            print("WEAPON_ASSET " + json.dumps({"id": weapon_id, "triangles": report0["triangles"], "bytes": report0["bytes"],
                                                 "length": report0.get("bounds", {}).get("length"), "problems": problems}), flush=True)
            if problems:
                failed.append(weapon_id)
        except Exception:  # noqa: BLE001 - report every design, then fail
            traceback.print_exc()
            failed.append(weapon_id)

if failed:
    print("WEAPON_BUILD_FAILED " + ",".join(failed), flush=True)
    sys.exit(1)
print("WEAPON_BUILD_COMPLETE", flush=True)
