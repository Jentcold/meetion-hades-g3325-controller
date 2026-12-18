"""Send exactly ONE command to the real mouse (owner-approved tests only).

    python tools/probe.py rate 1000        polling rate 125/250/500/1000
    python tools/probe.py level 2          switch to DPI level N (1-8)
    python tools/probe.py effect 0 0 0     raw lighting command 0D (effect, opt1, opt2)
    python tools/probe.py read 8b          read-only query 00/83/8B
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))

from hades import services, transport                      # noqa: E402
from hades.device import MouseDevice                        # noqa: E402
from hades.protocol import current_dpi_cmd, effect_cmd, report_rate_cmd  # noqa: E402


def main(argv: list[str]) -> None:
    if not argv:
        print(__doc__)
        return
    dev = MouseDevice(transport.HidTransport.open, log=print)
    dev.write_guard = services.vendor_guard()
    what, args = argv[0], [int(a, 16) if argv[0] == "read" else int(a) for a in argv[1:]]
    if what == "read":
        print("reply:", dev.read(args[0]).hex(" "))
        return
    pkt = {"rate": lambda: ("feature", report_rate_cmd(args[0])),
           "level": lambda: current_dpi_cmd(args[0]),
           "effect": lambda: effect_cmd(*args)}[what]()
    print("sending:", pkt[0], pkt[1].hex(" "))
    dev.send([pkt])
    print("sent OK")


if __name__ == "__main__":
    main(sys.argv[1:])
