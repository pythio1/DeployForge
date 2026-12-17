"""Run on a disposable CI host with a private broker, database and Docker daemon."""
import json
import os
import subprocess
import time
import urllib.error
import urllib.request
import uuid

base = "http://127.0.0.1:5189"
token = None


def request(path, body=None):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    data = None if body is None else json.dumps(body).encode()
    with urllib.request.urlopen(urllib.request.Request(base + path, data, headers), timeout=8) as response:
        return json.loads(response.read() or b"null")


def until(check, seconds=90):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        try:
            if result := check():
                return result
        except urllib.error.HTTPError as error:
            if error.code != 503:
                raise
        except urllib.error.URLError:
            pass
        time.sleep(0.5)
    raise TimeoutError("DeployForge restart check timed out")


def start(component):
    name = "DeployForge." + component
    return subprocess.Popen(["dotnet", f"src/{name}/bin/Release/net10.0/{name}.dll"])


if os.getenv("GITHUB_ACTIONS") != "true":
    raise SystemExit("Use an isolated GitHub Actions runner")

api = start("Api")
worker = None
try:
    def ready():
        request("/health/ready")
        return True

    until(ready)
    token = request("/api/auth/register", {
        "email": f"{uuid.uuid4()}@example.test", "password": uuid.uuid4().hex
    })["accessToken"]
    project = request("/api/projects", {
        "name": "Restart", "repositoryUrl": "https://github.com/pythio1/DeployForge.git"
    })
    pipelines = f"/api/projects/{project['id']}/pipelines"
    pipeline = request(pipelines, {"name": "Recovery", "steps": [{
        "name": "Stream", "order": 1,
        "command": "echo before; echo diagnostic >&2; sleep 12; echo after"
    }]})
    runs = f"{pipelines}/{pipeline['id']}/runs"
    run = runs + "/" + request(runs, {})["id"]
    worker = start("Runner")
    until(lambda: any(row["message"] == "diagnostic" for row in request(run + "/logs")))
    assert request(run)["status"] == "Running"
    worker.kill()
    worker.wait()
    worker = start("Runner")
    until(lambda: request(run)["status"] == "Succeeded", 150)
    assert request(run)["attemptCount"] == 2
    logs = request(run + "/logs")
    assert [row["message"] for row in logs].count("after") == 1
    assert len({row["sequence"] for row in logs}) == len(logs)
    with urllib.request.urlopen(urllib.request.Request(base + run + "/logs/stream",
            headers={"Authorization": f"Bearer {token}"}), timeout=10) as stream:
        assert sum(line.startswith(b"event: log") for line in stream) == len(logs)
finally:
    for process in (worker, api):
        if process and process.poll() is None:
            process.terminate()
            process.wait(timeout=20)
