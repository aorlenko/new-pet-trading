"""Run each backend suite independently with its required API fixture."""
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

backend = Path(__file__).resolve().parents[1] / "backend"
sys.path.insert(0, str(backend / "ReferenceData/tests"))
from test_bootstrap import running_backend


def run(test, *args):
    print(f"Running {test.relative_to(backend)}", flush=True)
    # Some suites have no main entry point. Discovery also fails on zero tests.
    command = [test, *args] if args else [
        "-m", "unittest", "discover", "-s", test.parent, "-p", test.name
    ]
    subprocess.run([shutil.which("python") or sys.executable, "-B", *command], check=True, timeout=300)


def check(test):
    dll = Path("bin/Debug/net10.0/TradingPets.Api.dll")
    if test.name in {"test_bootstrap.py", "test_purchase.py", "test_reference_reads.py"}:
        run(test, backend / dll)
    elif test.name in {"test_identity.py", "test_refresh.py"}:
        with tempfile.TemporaryDirectory() as tmp:
            root = backend
            if test.name == "test_refresh.py":
                # Keep the documented test-only endpoint out of the shipped API.
                root = shutil.copytree(backend, Path(tmp) / "api", ignore=shutil.ignore_patterns("bin", "obj"))
                fixture = test.with_name("README.md").read_text(encoding="utf-8").split("```csharp\n")[1].split("```")[0]
                (root / "Refresh/TemporaryRefreshPublisher.cs").write_text(fixture, encoding="utf-8")
                subprocess.run(["dotnet", "build", "--nologo"], cwd=root, check=True)
            with running_backend(root / dll, Path(tmp) / "test.db") as url:
                run(test, url)
    else:
        run(test)


if __name__ == "__main__":
    tests = sorted(backend.glob("**/tests/test_*.py"))
    if not tests:
        sys.exit("No backend suites found")
    failed = []
    for test in tests:
        try:
            check(test)
        except (subprocess.SubprocessError, RuntimeError) as error:
            print(error, flush=True)
            failed.append(test.name)
    if failed:
        sys.exit(f"Failed suites: {failed}")
