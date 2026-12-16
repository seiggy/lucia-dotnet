# PROTOTYPE: Lucia's container sandbox. Python runs inside a Hyperlight micro-VM; the container
# only carries the runtime. Run with --device /dev/kvm (Docker Desktop and Podman machines on
# Windows and Linux x64 provide it). It stays root inside the container: /dev/kvm needs it, and the
# code itself runs in the micro-VM, not in the container.
FROM python:3.12-slim
RUN pip install --no-cache-dir "hyperlight-sandbox[wasm,python_guest]==0.10.0"
COPY runner.py /runner.py
ENTRYPOINT ["python", "/runner.py"]
