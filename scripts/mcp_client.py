"""Small stdio client for exercising this project's actual MCP server."""
from __future__ import annotations

import collections
import json
import pathlib
import queue
import subprocess
import sys
import threading


class McpClient:
    def __init__(self, root=None, timeout=150):
        self.root = pathlib.Path(root or pathlib.Path(__file__).resolve().parents[1])
        config = json.loads((self.root / "artifacts/package/mcp.config.json").read_text(encoding="utf-8-sig"))
        entry = config["mcpServers"]["revit-2021"]
        self.process = subprocess.Popen(
            [entry["command"], *entry["args"]], cwd=self.root,
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, encoding="utf-8", creationflags=subprocess.CREATE_NO_WINDOW,
        )
        self.timeout = timeout
        self.sequence = 0
        self.messages = queue.Queue()
        self.errors = collections.deque(maxlen=100)
        threading.Thread(target=self._read_stdout, daemon=True).start()
        threading.Thread(target=self._read_stderr, daemon=True).start()
        try:
            self.info = self.request("initialize", {
                "protocolVersion": "2025-06-18", "capabilities": {},
                "clientInfo": {"name": "revit-mcp-verification", "version": "1"},
            })
            self.notify("notifications/initialized")
        except BaseException:
            self.close()
            raise

    def _read_stdout(self):
        for line in self.process.stdout:
            self.messages.put(line)
        self.messages.put(None)

    def _read_stderr(self):
        for line in self.process.stderr:
            self.errors.append(line.rstrip())

    def _send(self, message):
        self.process.stdin.write(json.dumps(message, ensure_ascii=False) + "\n")
        self.process.stdin.flush()

    def notify(self, method, params=None):
        message = {"jsonrpc": "2.0", "method": method}
        if params is not None:
            message["params"] = params
        self._send(message)

    def request(self, method, params=None):
        self.sequence += 1
        request_id = self.sequence
        message = {"jsonrpc": "2.0", "id": request_id, "method": method}
        if params is not None:
            message["params"] = params
        self._send(message)
        while True:
            try:
                line = self.messages.get(timeout=self.timeout)
            except queue.Empty as exc:
                raise TimeoutError("MCP response timed out; inspect operation status before retrying a write.") from exc
            if line is None:
                raise RuntimeError("MCP server stopped: " + "\n".join(self.errors)[-2000:])
            response = json.loads(line)
            if response.get("id") != request_id:
                continue
            if "error" in response:
                raise RuntimeError(json.dumps(response["error"], ensure_ascii=False))
            return response["result"]

    def call_raw(self, name, arguments=None):
        return self.request("tools/call", {"name": name, "arguments": arguments or {}})

    def call(self, name, arguments=None):
        result = self.call_raw(name, arguments)
        payload = result.get("structuredContent")
        if payload is None:
            payload = json.loads(result["content"][0]["text"])
        if result.get("isError"):
            error = payload.get("error", {})
            raise RuntimeError(f"{error.get('code')}: {error.get('message')}")
        return payload

    def close(self):
        if self.process.poll() is None:
            try:
                self.process.stdin.close()
            except OSError:
                pass
            try:
                self.process.wait(timeout=8)
            except subprocess.TimeoutExpired:
                self.process.terminate()
                self.process.wait(timeout=5)

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close()


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    invocation = json.load(sys.stdin)
    with McpClient() as client:
        result = client.call_raw(invocation["tool"], invocation.get("arguments", {}))
        print(json.dumps(result, ensure_ascii=False, indent=2))
