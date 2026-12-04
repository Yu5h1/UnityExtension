"""Where Unity editors and projects are, shared by the agent tools. No paths are hard-coded.

Each setting comes from the tool's command-line argument, else from unity_paths.local.json beside this file
(git-ignored, one per machine; copy unity_paths.example.json and fill it in):
  editorsRoot   (--editors-root)   folder holding <version>/Editor/Unity.exe for each installed editor
  projectsRoot  (--projects-root)  folder holding the Unity projects; every child with Assets/ and ProjectSettings/
A value may also be a list of folders. When a setting is missing, or a version is not under the editors root,
the tools stop and say what to set.

Run it directly to print what it finds: python unity_paths.py [--editors-root DIR] [--projects-root DIR]
"""
import glob
import json
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
LOCAL_FILE = os.path.join(HERE, "unity_paths.local.json")
EXAMPLE_FILE = os.path.join(HERE, "unity_paths.example.json")
EDITORS = ("editorsRoot", "--editors-root")
PROJECTS = ("projectsRoot", "--projects-root")

_overrides = {}


def set_overrides(editors_root=None, projects_root=None):
    """Roots given on a tool's command line; they take precedence over the local file."""
    _overrides[EDITORS[0]] = editors_root or None
    _overrides[PROJECTS[0]] = projects_root or None


def _local():
    try:
        with open(LOCAL_FILE, encoding="utf-8-sig") as f:
            data = json.load(f)
        return data if isinstance(data, dict) else {}
    except OSError:
        return {}
    except ValueError as e:
        raise SystemExit(f"cannot read {LOCAL_FILE}: {e} (in JSON write each backslash twice, or use /)")


def _resolve(setting):
    """(roots, source) for a setting: the argument, else the local file, else ([], None)."""
    key, arg = setting
    if _overrides.get(key):
        return [_overrides[key]], arg
    value = _local().get(key)
    values = value if isinstance(value, list) else [value]
    roots = [os.path.normpath(v) for v in values if isinstance(v, str) and v.strip()]
    return roots, (f"{os.path.basename(LOCAL_FILE)} {key}" if roots else None)


def editor_roots():
    return _resolve(EDITORS)[0]


def project_roots():
    return _resolve(PROJECTS)[0]


def missing_setting_message(setting):
    key, arg = setting
    return (f"{key} is not set: pass {arg}, or copy {os.path.basename(EXAMPLE_FILE)} to "
            f"{os.path.basename(LOCAL_FILE)} in {HERE} and fill in {key}")


def _describe(setting):
    roots, source = _resolve(setting)
    return f"{source} = {os.pathsep.join(roots)}" if roots else missing_setting_message(setting)


def editors_setting():
    return _describe(EDITORS)


def projects_setting():
    return _describe(PROJECTS)


def editor_exe(version):
    """Unity.exe of this version under the editors root, else None."""
    for root in editor_roots():
        exe = os.path.join(root, version, "Editor", "Unity.exe")
        if os.path.isfile(exe):
            return exe
    return None


def editor_dir(version):
    exe = editor_exe(version)
    return os.path.dirname(exe) if exe else None


def missing_editor_message(version):
    if not editor_roots():
        return f"editor {version} not found: {missing_setting_message(EDITORS)}"
    return f"editor {version} not found: {editors_setting()} (expected <root>\\{version}\\Editor\\Unity.exe)"


def installed_versions():
    found = set()
    for root in editor_roots():
        for exe in glob.glob(os.path.join(root, "*", "Editor", "Unity.exe")):
            found.add(os.path.basename(os.path.dirname(os.path.dirname(exe))))
    return sorted(found)


def projects():
    """Every Unity project directly under the projects root(s), sorted by path."""
    found = []
    for root in project_roots():
        found += [p for p in glob.glob(os.path.join(root, "*"))
                  if os.path.isdir(os.path.join(p, "Assets")) and os.path.isdir(os.path.join(p, "ProjectSettings"))]
    return sorted(set(found))


def project_version(project):
    try:
        with open(os.path.join(project, "ProjectSettings", "ProjectVersion.txt"), encoding="utf-8") as f:
            m = re.search(r"m_EditorVersion:\s*(\S+)", f.read())
        return m.group(1) if m else None
    except OSError:
        return None


def main(argv=None):
    import argparse
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--editors-root", help="folder holding <version>/Editor/Unity.exe; overrides the local file")
    parser.add_argument("--projects-root", help="folder holding Unity projects; overrides the local file")
    args = parser.parse_args(argv)
    set_overrides(args.editors_root, args.projects_root)
    installed = set(installed_versions())
    print("editors:", editors_setting())
    print("installed editors:", ", ".join(sorted(installed)) or "none")
    print("projects:", projects_setting())
    for p in projects():
        v = project_version(p)
        print(f"  {v or '?':<14} {'installed' if v in installed else 'not installed':<14} {p}")


if __name__ == "__main__":
    main()
