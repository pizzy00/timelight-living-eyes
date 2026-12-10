"""serve_preview.py: Zero-dependency local HTTP server for the KLS Living Eyes 3D Web Preview GUI."""
from __future__ import annotations

import functools
import http.server
import os
import socketserver
import sys
from pathlib import Path

PREVIEW_DIR = Path(__file__).resolve().parent
PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 8791


class QuietHandler(http.server.SimpleHTTPRequestHandler):
    def end_headers(self):
        self.send_header("Cache-Control", "no-store")
        super().end_headers()

    def log_message(self, format, *args):
        pass


def main():
    handler = functools.partial(QuietHandler, directory=str(PREVIEW_DIR))
    socketserver.TCPServer.allow_reuse_address = True
    with socketserver.TCPServer(("127.0.0.1", PORT), handler) as httpd:
        print(f"KLS Living Eyes 3D Preview GUI running at http://127.0.0.1:{PORT}/", flush=True)
        httpd.serve_forever()


if __name__ == "__main__":
    main()
