# Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
# SPDX-License-Identifier: ISC
"""Run the existing Basilisk live tests serially in a separate process."""

import os
from pathlib import Path
import signal
import socket
import subprocess
import sys
import tempfile

from player import profile


def run(app, basilisk, folder):
    import pooch

    # Do not attach a test simulation to another local Vizard session.
    with socket.socket() as port:
        port.bind(("127.0.0.1", 5556))
    folder.mkdir()
    with tempfile.TemporaryDirectory() as temp, (folder / "opnav.log").open("w") as log:
        home = Path(temp)
        env = profile(home)
        # Reuse the Basilisk cache even when the Vizard profile has an isolated HOME.
        cache = os.environ.get("BSK_SUPPORT_DATA_CACHE") or pooch.os_cache("bsk_support_data")
        env["BSK_SUPPORT_DATA_CACHE"] = str(Path(cache).expanduser().resolve())
        env.update(MPLBACKEND="Agg", MPLCONFIGDIR=str(home / "mpl"))
        with subprocess.Popen(
            [sys.executable, "-B", __file__, app, basilisk], cwd=folder, env=env,
            start_new_session=True, stdout=log, stderr=subprocess.STDOUT,
        ) as process:
            try:
                if process.wait(timeout=900):
                    raise RuntimeError(f"OpNav tests failed. See {log.name}")
            finally:
                # A hung simulation may also have a player in its private process group.
                if process.poll() is None:
                    os.killpg(process.pid, signal.SIGKILL)
    passed = [line for line in (folder / "opnav.log").read_text(errors="replace").splitlines()
              if line.startswith("PASS scenario_")]
    if len(passed) != 9 or len(set(passed)) != 9:
        raise RuntimeError(f"Incomplete OpNav run. See {folder / 'opnav.log'}")
    return "Nine live scenarios passed"


def live_cases(app, basilisk):
    if not __debug__:
        raise RuntimeError("Basilisk's live checks require Python assertions")
    sys.path.insert(0, str(basilisk / "src/tests"))
    import test_bskTestOpNav as tests

    tests.BSK_OpNav.appPath = str(app / "Contents/MacOS/Vizard")
    tests.simHelpers.saveScenarioFigure = lambda name, fig, path: fig.savefig(Path(name).name + ".png")
    names = tests.testScripts
    if len(set(names)) != 9 or len(names) != 9:
        raise RuntimeError("Review the changed Basilisk OpNav test inventory")
    # Keep the scenario runner's logging and cleanup, and record each completed case.
    run_case = tests._run_live_case

    def observed(name):
        print("START", name, flush=True)
        run_case(name)
        print("PASS", name, flush=True)

    tests._run_live_case = observed
    tests.test_opnavBskScenarios(False)


if __name__ == "__main__":
    live_cases(Path(sys.argv[1]), Path(sys.argv[2]))
