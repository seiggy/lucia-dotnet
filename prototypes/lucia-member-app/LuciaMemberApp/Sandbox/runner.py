"""Reads {"code": str, "domains": [str]} on stdin, runs the code in a Hyperlight sandbox, and
writes {"exit_code", "stdout", "stderr"} as JSON on stdout."""
import json
import sys

from hyperlight_sandbox import Sandbox

request = json.load(sys.stdin)
sandbox = Sandbox(backend="wasm", module="python_guest.path", temp_output=True)
for domain in request.get("domains", []):
    sandbox.allow_domain(domain)
result = sandbox.run(request["code"])
json.dump({"exit_code": result.exit_code, "stdout": result.stdout, "stderr": result.stderr}, sys.stdout)
