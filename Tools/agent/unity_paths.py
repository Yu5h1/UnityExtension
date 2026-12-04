"""Where Unity editors and projects are, shared by the agent tools. No paths are hard-coded.

Editors: <editors root>/<version>/Editor/Unity.exe. The editors root is the tool's --editors-root argument,
else the UNITY_EDITORS_ROOT environment variable (several roots separated by os.pathsep).
Projects: every folder with Assets/ and ProjectSettings/ directly under the projects root: the tool's
--projects-root argument, else the UNITY_PROJECTS_ROOT environment variable.
When neither is set, or a version is not under the editors root, the tools fail and say which variable to set.

Run it directly to print what it finds: python unity_paths.py [--editors-root DIR] [--projects-root DIR]
"""
import glob
import os
import re

EDITORS_ROOT_ENV = "UNITY_EDITORS_ROOT"
PROJECTS_ROOT_ENV = "UNITY_PROJECTS_ROOT"

_overrides = {EDITORS_ROOT_ENV: None, PROJECTS_ROOT_ENV: None}


def set_overrides(editors_root=None, projects_root=None):
    """Roots given on a tool's command line; they take precedence over the environment variables."""
    _overrides[EDITORS_ROOT_ENV] = editors_root or None
    _overrides[PROJECTS_ROOT_ENV] = projects_root or None


def _roots(env):
    value = _overrides[env] or os.environ.get(env, "")
    return [os.path.normpath(p) for p in value.split(os.pathsep) if p.strip()]


def editor_roots():
    return _roots(EDITORS_ROOT_ENV)


def project_roots():
    return _roots(PROJECTS_ROOT_ENV)


def editors_setting():
    """How the editors root was given, for messages."""
    roots = editor_roots()
    if not roots:
        return f"--editors-root and {EDITORS_ROOT_ENV} are not set"
    source = "--editors-root" if _overrides[EDITORS_ROOT_ENV] else EDITORS_ROOT_ENV
    return f"{source} = {os.pathsep.join(roots)}"


def projects_setting():
    roots = project_roots()
    if not roots:
        return f"--projects-root and {PROJECTS_ROOT_ENV} are not set"
    source = "--projects-root" if _overrides[PROJECTS_ROOT_ENV] else PROJECTS_ROOT_ENV
    return f"{source} = {os.pathsep.join(roots)}"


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
    parser.add_argument("--editors-root", help=f"folder holding <version>/Editor/Unity.exe; overrides {EDITORS_ROOT_ENV}")
    parser.add_argument("--projects-root", help=f"folder holding Unity projects; overrides {PROJECTS_ROOT_ENV}")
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
