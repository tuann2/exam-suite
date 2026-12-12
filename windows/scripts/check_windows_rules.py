#!/usr/bin/env python3
"""Luật repo của bản Windows (ADR 0003, 0015, 0016; plan-windows-v1.md Phần 4), chạy mọi nơi chỉ với thư viện chuẩn.

1. Gói NuGet chỉ theo danh sách của ADR 0016 (`Directory.Packages.props`); không khai báo phiên bản trực tiếp trong
   project (quản gói tập trung); gói chỉ cho test không vào project app.
2. Project thuần (`ExamSuite.Core`, `.Data`, `.ViewModels`, `.Authoring.Core`, `.Import`) nhắm `net10.0`, không Windows
   SDK, không gói giao diện.
3. Ranh giới hai bản app (ADR 0003): `ExamSuite.Student` (kể cả gián tiếp qua project nó tham chiếu) không tới
   `ExamSuite.Authoring*`, `ExamSuite.Import`. Với `--publish-dir <thư mục>`: thư mục publish của bản Học viên không có
   DLL của chúng.
4. Chuỗi giao diện: mọi khoá `.resw` của `vi-VN` có ở `en-US` và ngược lại, không giá trị rỗng; XAML không có chữ cứng
   (thuộc tính chữ hiển thị phải là binding hoặc tra `x:Uid`).
5. Với `--release-dir <thư mục>`: binary Release không chứa chuỗi của chế độ cô lập UI test (`ExamSuiteUITest`).

Mỗi lần chạy tự kiểm âm/dương trên dữ liệu dựng sẵn trước khi kiểm repo.

  python3 windows/scripts/check_windows_rules.py [--publish-dir D] [--release-dir D]
  python3 windows/scripts/check_windows_rules.py --self-test
"""
from __future__ import annotations

import re
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

WINDOWS = Path(__file__).resolve().parent.parent

# ADR 0016. Tiền tố cho gói đi kèm (vd. Microsoft.Windows.SDK.BuildTools kéo theo bởi Windows App SDK).
APP_PACKAGES = {"Microsoft.WindowsAppSDK", "Microsoft.Windows.SDK.BuildTools", "Microsoft.Data.Sqlite",
                "Microsoft.Data.Sqlite.Core", "SQLitePCLRaw.bundle_e_sqlite3"}
TEST_PACKAGES = {"Microsoft.NET.Test.Sdk", "xunit", "xunit.runner.visualstudio", "FlaUI.Core", "FlaUI.UIA3",
                 "Axe.Windows"}
UI_PACKAGES = {"Microsoft.WindowsAppSDK", "Microsoft.Windows.SDK.BuildTools"}
PORTABLE = {"ExamSuite.Core", "ExamSuite.Data", "ExamSuite.ViewModels", "ExamSuite.Authoring.Core", "ExamSuite.Import"}
ADMIN_ONLY = ("ExamSuite.Authoring", "ExamSuite.Import")
STUDENT = "ExamSuite.Student"
UI_CODE_PROJECTS = ("ExamSuite.UI", "ExamSuite.Student", "ExamSuite.Admin")
# Chữ cái có dấu tiếng Việt (và đ): chuỗi C# chứa chúng ở project giao diện phải lấy từ .resw.
VIETNAMESE = re.compile(r"[àáảãạăằắẳẵặâầấẩẫậèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵđ]", re.IGNORECASE)
STRING_LITERAL = re.compile(r'\$?@?"(?:[^"\\\n]|\\.)*"')
XAML_TEXT_ATTRS = {"Text", "Content", "Header", "PlaceholderText", "Title", "Label", "Description",
                   "ToolTipService.ToolTip", "AutomationProperties.Name", "AutomationProperties.HelpText"}
ISOLATION_MARKER = b"ExamSuiteUITest"


SKIPPED_DIRS = {"bin", "obj", "artifacts"}


def skipped(path: Path) -> bool:
    """Thư mục build/đóng gói không thuộc mã nguồn; trên Windows glob không phân biệt hoa thường nên thư mục như
    Microsoft.UI.Xaml khớp *.xaml (CI PR #19): chỉ xét file."""
    return bool(SKIPPED_DIRS & set(path.parts)) or not path.is_file()


def local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def read_xml(path: Path) -> ET.Element:
    return ET.parse(path).getroot()


def package_versions(props: Path) -> set[str]:
    if not props.exists():
        return set()
    return {e.get("Include", "") for e in read_xml(props).iter() if local(e.tag) == "PackageVersion"}


def project_info(csproj: Path) -> dict:
    root = read_xml(csproj)
    refs, packages, direct_versions, frameworks = [], [], [], []
    for e in root.iter():
        tag = local(e.tag)
        if tag == "ProjectReference":
            refs.append((csproj.parent / e.get("Include", "").replace("\\", "/")).resolve())
        elif tag == "PackageReference":
            packages.append(e.get("Include", ""))
            if e.get("Version") or e.get("VersionOverride"):
                direct_versions.append(e.get("Include", ""))
        elif tag in ("TargetFramework", "TargetFrameworks") and e.text:
            frameworks += [f.strip() for f in e.text.split(";") if f.strip()]
    is_test = any(local(e.tag) == "IsTestProject" and (e.text or "").strip().lower() == "true" for e in root.iter())
    return {"name": csproj.stem, "refs": refs, "packages": packages, "direct": direct_versions,
            "frameworks": frameworks, "is_test": is_test}


def check_projects(root: Path) -> list[str]:
    root = root.resolve()
    problems = []
    allowed = APP_PACKAGES | TEST_PACKAGES
    for name in sorted(package_versions(root / "Directory.Packages.props") - allowed):
        problems.append(f"Directory.Packages.props: gói {name} không có trong ADR 0016")
    projects = {p.resolve(): project_info(p) for p in root.rglob("*.csproj") if not skipped(p)}
    for path, info in projects.items():
        rel = path.relative_to(root)
        for name in info["direct"]:
            problems.append(f"{rel}: {name} khai báo phiên bản trực tiếp (dùng Directory.Packages.props)")
        for name in info["packages"]:
            if name not in allowed:
                problems.append(f"{rel}: gói {name} không có trong ADR 0016")
            if name in TEST_PACKAGES and not info["is_test"]:
                problems.append(f"{rel}: gói chỉ cho test {name} trong project không phải test")
        if info["name"] in PORTABLE:
            if info["frameworks"] != ["net10.0"]:
                problems.append(f"{rel}: project thuần phải nhắm đúng net10.0, đang là {info['frameworks']}")
            for name in info["packages"]:
                if name in UI_PACKAGES:
                    problems.append(f"{rel}: project thuần không được dùng {name}")
    by_name = {info["name"]: path for path, info in projects.items()}
    if STUDENT in by_name:
        seen, stack = set(), [by_name[STUDENT]]
        while stack:
            current = stack.pop()
            if current in seen or current not in projects:
                continue
            seen.add(current)
            for ref in projects[current]["refs"]:
                if ref.stem.startswith(ADMIN_ONLY):
                    problems.append(f"ADR 0003: {STUDENT} tới {ref.stem} qua {projects[current]['name']}")
                stack.append(ref)
    return problems


def check_strings(root: Path) -> list[str]:
    root = root.resolve()
    problems = []
    for strings in root.rglob("Strings"):
        if not strings.is_dir() or SKIPPED_DIRS & set(strings.parts):
            continue
        vi, en = strings / "vi-VN" / "Resources.resw", strings / "en-US" / "Resources.resw"
        if not vi.exists() and not en.exists():
            continue
        def keys(path: Path) -> dict[str, str]:
            if not path.exists():
                return {}
            return {d.get("name", ""): (d.findtext("value") or "") for d in read_xml(path) if local(d.tag) == "data"}
        kv, ke = keys(vi), keys(en)
        rel = strings.relative_to(root)
        for k in sorted(set(kv) - set(ke)):
            problems.append(f"{rel}: khoá {k} thiếu bản en-US")
        for k in sorted(set(ke) - set(kv)):
            problems.append(f"{rel}: khoá {k} thiếu bản vi-VN")
        for k, v in sorted({**{f'vi-VN/{a}': b for a, b in kv.items()}, **{f'en-US/{a}': b for a, b in ke.items()}}.items()):
            if not v.strip():
                problems.append(f"{rel}: {k} rỗng")
    for project in UI_CODE_PROJECTS:
        for cs in (root / "src" / project).rglob("*.cs") if (root / "src" / project).exists() else []:
            if skipped(cs):
                continue
            for number, line in enumerate(cs.read_text(encoding="utf-8").splitlines(), 1):
                code = line.split("//", 1)[0] if "l10n-ignore" not in line else ""
                if code.lstrip().startswith(("///", "*")):
                    continue
                for literal in STRING_LITERAL.findall(code):
                    if VIETNAMESE.search(literal):
                        problems.append(f"{cs.relative_to(root)}:{number}: chuỗi tiếng Việt viết cứng {literal} (dùng Loc.S và .resw)")
    for xaml in root.rglob("*.xaml"):
        if skipped(xaml):
            continue
        try:
            tree = read_xml(xaml)
        except ET.ParseError as e:
            problems.append(f"{xaml.relative_to(root)}: XAML hỏng: {e}")
            continue
        for e in tree.iter():
            for attr, value in e.attrib.items():
                name = local(attr)
                if name in XAML_TEXT_ATTRS and re.search(r"[^\W\d_]", value) and not value.strip().startswith("{"):
                    problems.append(f"{xaml.relative_to(root)}: chữ cứng {name}=\"{value}\" (dùng x:Uid và .resw)")
    return problems


def check_publish(publish: Path) -> list[str]:
    return [f"ADR 0003: thư mục publish bản Học viên có {p.name}" for p in publish.rglob("*.dll") if p.is_file() and p.stem.startswith(ADMIN_ONLY)]


def check_release(release: Path) -> list[str]:
    problems = []
    for p in [f for f in list(release.rglob("ExamSuite*.dll")) + list(release.rglob("ExamSuite*.exe")) if f.is_file()]:
        if ISOLATION_MARKER in p.read_bytes() or ISOLATION_MARKER.decode().encode("utf-16-le") in p.read_bytes():
            problems.append(f"{p.name}: binary Release có chuỗi chế độ cô lập {ISOLATION_MARKER.decode()}")
    return problems


def write(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")


def csproj(framework: str, refs: list[str] = (), packages: list[str] = (), test: bool = False, versioned: str = "") -> str:
    items = "".join(f'<ProjectReference Include="{r}" />' for r in refs)
    items += "".join(f'<PackageReference Include="{p}" />' for p in packages)
    if versioned:
        items += f'<PackageReference Include="{versioned}" Version="1.0.0" />'
    flag = "<IsTestProject>true</IsTestProject>" if test else ""
    return f'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>{framework}</TargetFramework>{flag}</PropertyGroup><ItemGroup>{items}</ItemGroup></Project>'


def resw(entries: dict[str, str]) -> str:
    body = "".join(f'<data name="{k}" xml:space="preserve"><value>{v}</value></data>' for k, v in entries.items())
    return f"<root>{body}</root>"


def self_test() -> list[str]:
    failures = []
    with tempfile.TemporaryDirectory() as tmp:
        good = Path(tmp, "good")
        write(good / "Directory.Packages.props", '<Project><ItemGroup><PackageVersion Include="xunit" Version="1" /><PackageVersion Include="Microsoft.WindowsAppSDK" Version="1" /></ItemGroup></Project>')
        write(good / "src/ExamSuite.Core/ExamSuite.Core.csproj", csproj("net10.0"))
        write(good / "src/ExamSuite.UI/ExamSuite.UI.csproj", csproj("net10.0-windows10.0.22621.0", ["../ExamSuite.Core/ExamSuite.Core.csproj"], ["Microsoft.WindowsAppSDK"]))
        write(good / "src/ExamSuite.Student/ExamSuite.Student.csproj", csproj("net10.0-windows10.0.22621.0", ["../ExamSuite.UI/ExamSuite.UI.csproj"]))
        write(good / "src/ExamSuite.Admin/ExamSuite.Admin.csproj", csproj("net10.0-windows10.0.22621.0", ["../ExamSuite.UI/ExamSuite.UI.csproj", "../ExamSuite.Import/ExamSuite.Import.csproj"]))
        write(good / "src/ExamSuite.Import/ExamSuite.Import.csproj", csproj("net10.0"))
        write(good / "tests/T/T.csproj", csproj("net10.0", packages=["xunit"], test=True))
        write(good / "src/ExamSuite.UI/Strings/vi-VN/Resources.resw", resw({"Library.Title": "Thư viện"}))
        write(good / "src/ExamSuite.UI/Strings/en-US/Resources.resw", resw({"Library.Title": "Library"}))
        write(good / "src/ExamSuite.UI/Views/A.xaml", '<Page xmlns="x" xmlns:x="y"><TextBlock x:Uid="Library" Text="{x:Bind Title}" /><TextBlock Text="12" /></Page>')
        write(good / "src/ExamSuite.UI/Views/C.cs", 'class C { string s = Loc.S("Library.Title"); // Thư viện\n string log = "lỗi"; // l10n-ignore\n}')
        if (p := check_projects(good) + check_strings(good)):
            failures.append(f"dữ liệu đúng bị báo: {p}")

        def expect(name: str, mutate, checker) -> None:
            bad = Path(tmp, name)
            import shutil
            shutil.copytree(good, bad)
            mutate(bad)
            if not checker(bad):
                failures.append(f"đối chứng âm '{name}' không bị bắt")

        expect("goi-la", lambda b: write(b / "Directory.Packages.props", '<Project><ItemGroup><PackageVersion Include="Newtonsoft.Json" Version="1" /></ItemGroup></Project>'), check_projects)
        expect("phien-ban-truc-tiep", lambda b: write(b / "src/ExamSuite.Core/ExamSuite.Core.csproj", csproj("net10.0", versioned="xunit")), check_projects)
        expect("goi-test-vao-app", lambda b: write(b / "src/ExamSuite.UI/ExamSuite.UI.csproj", csproj("net10.0-windows10.0.22621.0", packages=["xunit"])), check_projects)
        expect("loi-co-windows", lambda b: write(b / "src/ExamSuite.Core/ExamSuite.Core.csproj", csproj("net10.0-windows10.0.22621.0")), check_projects)
        expect("loi-co-winui", lambda b: write(b / "src/ExamSuite.Core/ExamSuite.Core.csproj", csproj("net10.0", packages=["Microsoft.WindowsAppSDK"])), check_projects)
        expect("hoc-vien-toi-import-gian-tiep", lambda b: write(b / "src/ExamSuite.UI/ExamSuite.UI.csproj", csproj("net10.0-windows10.0.22621.0", ["../ExamSuite.Import/ExamSuite.Import.csproj"])), check_projects)
        expect("thieu-khoa-en", lambda b: write(b / "src/ExamSuite.UI/Strings/en-US/Resources.resw", resw({})), check_strings)
        expect("khoa-rong", lambda b: write(b / "src/ExamSuite.UI/Strings/en-US/Resources.resw", resw({"Library.Title": " "})), check_strings)
        expect("chu-cung-xaml", lambda b: write(b / "src/ExamSuite.UI/Views/A.xaml", '<Page xmlns="x"><Button Content="Thêm đề" /></Page>'), check_strings)
        expect("chu-viet-cung-trong-code", lambda b: write(b / "src/ExamSuite.UI/Views/B.cs", 'class B { string s = "Thêm đề"; }'), check_strings)
        expect("chu-cung-tooltip", lambda b: write(b / "src/ExamSuite.UI/Views/A.xaml", '<Page xmlns="x"><Button ToolTipService.ToolTip="Add" /></Page>'), check_strings)

        publish = Path(tmp, "publish")
        write(publish / "ExamSuite.Core.dll", "x")
        if check_publish(publish):
            failures.append("publish đúng bị báo")
        write(publish / "ExamSuite.Authoring.Core.dll", "x")
        if not check_publish(publish):
            failures.append("đối chứng âm publish có Authoring không bị bắt")

        release = Path(tmp, "release")
        write(release / "ExamSuite.Student.dll", "abc")
        if check_release(release):
            failures.append("release đúng bị báo")
        (release / "ExamSuite.UI.dll").write_bytes("ExamSuiteUITest".encode("utf-16-le"))
        if not check_release(release):
            failures.append("đối chứng âm release có chuỗi cô lập (UTF-16) không bị bắt")
    return failures


def main(argv: list[str]) -> int:
    # Windows in bằng bảng mã cp1252 nếu không bật UTF-8: câu tiếng Việt làm script lỗi (CI lần đầu, PR #17).
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8", errors="replace")
    failures = self_test()
    if failures:
        print("check_windows_rules: tự kiểm thất bại:", *failures, sep="\n  ")
        return 1
    if argv[:1] == ["--self-test"]:
        print("check_windows_rules: tự kiểm âm/dương đạt")
        return 0
    problems = check_projects(WINDOWS) + check_strings(WINDOWS)
    args = iter(argv)
    for arg in args:
        if arg == "--publish-dir":
            problems += check_publish(Path(next(args)))
        elif arg == "--release-dir":
            problems += check_release(Path(next(args)))
        else:
            print(__doc__)
            return 2
    if problems:
        print("check_windows_rules: vi phạm:", *problems, sep="\n  ")
        return 1
    print("check_windows_rules: tự kiểm âm/dương đạt; luật của windows/ đạt")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
