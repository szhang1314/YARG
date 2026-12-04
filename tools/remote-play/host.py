"""Start a Remote Play session.

    tools/remote-play/.venv/Scripts/python.exe tools/remote-play/host.py [--port 8642]

Prints the join link (and opens the host dashboard with a QR code). Turn on
Settings > Other > "Enable Remote Play" in YARG. YARG's main-menu "Remote Play" button runs
this script itself (with --no-browser). See README.md for firewall/Wi-Fi setup.
"""
from __future__ import annotations

import argparse
import asyncio
import logging
import logging.handlers
import sys
import webbrowser
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from aiohttp import web  # noqa: E402

from remote_play.server import Host, lan_addresses  # noqa: E402
from remote_play.session import Session  # noqa: E402
from remote_play.yarg_link import YARG_PORT, YargLink  # noqa: E402


def _quiet_resets(loop, context) -> None:
    # On Windows, every phone that drops off without closing (screen lock, Wi-Fi) makes
    # asyncio print a ConnectionResetError traceback; the event log already says it left.
    if isinstance(context.get("exception"), ConnectionResetError):
        return
    loop.default_exception_handler(context)


async def main(args) -> None:
    asyncio.get_running_loop().set_exception_handler(_quiet_resets)
    session = Session(max_players=args.max_players, token=args.token)
    host = Host(session, args.port)
    host.link = await YargLink.open(port=args.yarg_port, on_message=host.on_yarg_message,
                                    on_connect=host.on_yarg_connect)

    runner = web.AppRunner(host.app())
    await runner.setup()
    await web.TCPSite(runner, args.bind, args.port).start()

    print("\nRemote Play is running.")
    print("  Join link (same Wi-Fi):")
    for ip in lan_addresses():
        print(f"    {host.join_url(ip)}")
    dash = f"http://127.0.0.1:{args.port}/host"
    print(f"  Host dashboard + QR code: {dash}")
    print("  In YARG: Settings > Other > Enable Remote Play.  Ctrl+C to stop.\n")
    if not args.no_browser:
        webbrowser.open(dash)
    try:
        await host.stopped.wait()   # YARG's "Stop Session" (/api/shutdown); Ctrl+C also ends it
        print("Remote Play stopped.")
    finally:
        host.link.close()
        await runner.cleanup()


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--port", type=int, default=8642)
    ap.add_argument("--bind", default="0.0.0.0", help="address to listen on (default: all)")
    ap.add_argument("--yarg-port", type=int, default=YARG_PORT)
    ap.add_argument("--max-players", type=int, default=4)
    ap.add_argument("--token", help="fixed session code (default: random each run)")
    ap.add_argument("--no-browser", action="store_true")
    ap.add_argument("-v", "--verbose", action="store_true")
    a = ap.parse_args()
    # Also to a file: when YARG starts the host there is no terminal to read.
    log_dir = Path(__file__).resolve().parent / "logs"
    log_dir.mkdir(exist_ok=True)
    file_log = logging.handlers.RotatingFileHandler(log_dir / "host.log", maxBytes=1_000_000,
                                                    backupCount=2, encoding="utf-8")
    logging.basicConfig(level=logging.DEBUG if a.verbose else logging.INFO,
                        format="%(asctime)s %(name)s %(message)s",
                        handlers=[logging.StreamHandler(), file_log])
    logging.getLogger("remote_play").info("host starting on port %d (log: %s)", a.port,
                                          log_dir / "host.log")
    if not a.verbose:
        # one line per HTTP request; YARG's dialog polls /api/status every second
        logging.getLogger("aiohttp.access").setLevel(logging.WARNING)
    try:
        asyncio.run(main(a))
    except KeyboardInterrupt:
        pass
