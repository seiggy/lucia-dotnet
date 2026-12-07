#!/usr/bin/env bash
set -euo pipefail

script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
provision="$script_dir/rootfs/usr/libexec/lucia/lucia-provision-target"
work_dir="$(mktemp -d)"
target_root="$work_dir/target"
target_lucia_root="$work_dir/lucia"
target_data_root="$work_dir/data"
state_dir="$work_dir/state"
nmcli_log="$work_dir/nmcli.log"
fail_checkpoint="$work_dir/fail-checkpoint"
trap 'rm -rf "$work_dir"' EXIT

mkdir -p \
    "$target_root/etc/NetworkManager/system-connections" \
    "$target_lucia_root/current/manager" \
    "$target_data_root" \
    "$state_dir"
printf 'lucia\n' > "$target_root/etc/hostname"
mkdir -p "$target_root/usr/share/zoneinfo/America" "$target_root/usr/share/zoneinfo/Etc"
printf 'TZif' > "$target_root/usr/share/zoneinfo/America/New_York"
printf 'TZif' > "$target_root/usr/share/zoneinfo/Etc/UTC"
cat > "$target_root/etc/hosts" <<'EOF'
127.0.0.1 localhost
127.0.1.1 lucia
EOF
cat > "$target_root/etc/shadow" <<'EOF'
root:!:20000:0:99999:7:::
lucia-recovery:!:20000:0:99999:7:::
EOF
cat > "$state_dir/provisioning.json" <<'EOF'
{"hostname":"lucia-lab","timeZone":"America/New_York","recoveryPasswordHash":"$6$salt$hashed-password","dashboardApiKey":"lk_dashboard-bootstrap-key-1234567890","wifi":{"ssid":"Lab WiFi","passphrase":"lab wifi password"}}
EOF
chmod 0600 "$state_dir/provisioning.json"
printf 'old-manager\n' > "$target_lucia_root/current/manager/lucia.ApplianceManager"
printf 'untrimmed-manager\n' > "$work_dir/lucia.ApplianceManager"
cat > "$work_dir/nmcli" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
printf '%s\n' "$*" >> "$LUCIA_TEST_NMCLI_LOG"
if [[ "$*" == "--terse --fields DEVICE,TYPE device status" ]]; then
    printf 'wlan0:wifi\n'
elif [[ "$*" == "--wait 30 connection up id lucia-home ifname wlan0" \
        && -f "$LUCIA_TEST_FAIL_CHECKPOINT" ]]; then
    exit 1
fi
EOF
chmod +x "$work_dir/nmcli"

python3 - "$provision" "$target_root" <<'PY'
import pathlib
import runpy
import sys

provision = runpy.run_path(sys.argv[1])["provision"]
root = pathlib.Path(sys.argv[2])
paths = [root / "etc" / name for name in ("hostname", "hosts", "shadow")]
before = [path.read_bytes() for path in paths]
try:
    provision(
        root,
        {"hostname": "must-not-change", "recoveryPasswordHash": "invalid"},
        root / "missing.crt",
        root / "missing.key",
    )
except ValueError as error:
    assert "password hash is invalid" in str(error)
else:
    raise AssertionError("Invalid recovery password hash was accepted")
assert [path.read_bytes() for path in paths] == before
PY

LUCIA_INSTALLER_STATE_DIR="$state_dir" \
LUCIA_TARGET_ROOT="$target_root" \
    "$provision" --recovery-only
grep -q '^lucia-recovery:\$6\$salt\$hashed-password:' \
    "$target_root/etc/shadow"
[[ -e "$state_dir/provisioning.json" ]]
[[ ! -e "$target_root/etc/NetworkManager/system-connections/lucia-home.nmconnection" ]]
echo "PASS: installer recovery password is usable before target provisioning"

LUCIA_MANAGER_OVERRIDE="$work_dir/lucia.ApplianceManager" \
LUCIA_NMCLI_PATH="$work_dir/nmcli" \
LUCIA_NM_RUNTIME_PROFILE_PATH="$work_dir/runtime-lucia-home.nmconnection" \
LUCIA_INSTALLER_STATE_DIR="$state_dir" \
LUCIA_TEST_FAIL_CHECKPOINT="$fail_checkpoint" \
LUCIA_TEST_NMCLI_LOG="$nmcli_log" \
LUCIA_TARGET_DATA_ROOT="$target_data_root" \
LUCIA_TARGET_LUCIA_ROOT="$target_lucia_root" \
LUCIA_TARGET_ROOT="$target_root" \
    "$provision" /dev/disk/by-id/nvme-lab

grep -qx 'lucia-lab' "$target_root/etc/hostname"
grep -qx '127.0.1.1 lucia-lab' "$target_root/etc/hosts"
grep -q '^lucia-recovery:\$6\$salt\$hashed-password:' \
    "$target_root/etc/shadow"
grep -Fqx 'ssid=Lab\sWiFi' \
    "$target_root/etc/NetworkManager/system-connections/lucia-home.nmconnection"
grep -Fqx 'psk=lab\swifi\spassword' \
    "$target_root/etc/NetworkManager/system-connections/lucia-home.nmconnection"
[[ "$(stat --format '%a' \
    "$target_root/etc/NetworkManager/system-connections/lucia-home.nmconnection")" == "600" ]]
[[ ! -e "$state_dir/provisioning.json" ]]
grep -q '^status=provisioned$' "$state_dir/provision.state"
grep -q '^hostname=lucia-lab$' "$state_dir/provision.state"
grep -q '^time_zone=America/New_York$' "$state_dir/provision.state"
[[ "$(readlink "$target_root/etc/localtime")" == /usr/share/zoneinfo/America/New_York ]]
grep -qx 'America/New_York' "$target_root/etc/timezone"
openssl x509 \
    -in "$target_root/etc/lucia/tls/agenthost.crt" \
    -checkhost lucia-lab.local \
    -noout
openssl pkey \
    -in "$target_root/etc/lucia/tls/agenthost.key" \
    -check \
    -noout >/dev/null
[[ "$(stat --format '%a' "$target_root/etc/lucia/tls/agenthost.crt")" == "644" ]]
[[ "$(stat --format '%a:%g' "$target_root/etc/lucia/tls/agenthost.key")" == "640:1100" ]]
cmp -s "$target_root/etc/lucia/tls/agenthost.crt" \
    "$target_data_root/config/tls/agenthost.crt"
cmp -s "$target_root/etc/lucia/tls/agenthost.key" \
    "$target_data_root/config/tls/agenthost.key"
[[ "$(stat --format '%a:%g' "$target_data_root/config/tls/agenthost.key")" == "640:1100" ]]
[[ ! -e "$state_dir/agenthost-tls" ]]
python3 - "$target_data_root/db/lucia-config.db" <<'PY'
import hashlib
import sqlite3
import sys

with sqlite3.connect(sys.argv[1]) as connection:
    row = connection.execute(
        "SELECT key_hash, name, scopes FROM api_keys"
    ).fetchone()

assert row == (
    hashlib.sha256(b"lk_dashboard-bootstrap-key-1234567890").hexdigest(),
    "Dashboard",
    '["*","admin:appliance"]',
)
PY
cmp -s \
    "$work_dir/lucia.ApplianceManager" \
    "$target_lucia_root/current/manager/lucia.ApplianceManager"
[[ "$(stat --format '%a' \
    "$target_lucia_root/current/manager/lucia.ApplianceManager")" == "755" ]]
grep -q '^--wait 30 connection up id lucia-home ifname wlan0$' \
    "$nmcli_log"
grep -Fq "connection load $work_dir/runtime-lucia-home.nmconnection" \
    "$nmcli_log"
[[ ! -e "$work_dir/runtime-lucia-home.nmconnection" ]]
grep -q '^connection delete id lucia-home$' "$nmcli_log"
grep -q '^--wait 30 connection up id lucia-setup ifname wlan0$' "$nmcli_log"

echo "PASS: target receives recovery, network, and manager configuration"

cat > "$state_dir/provisioning.json" <<'EOF'
{"hostname":"lucia-lab","recoveryPasswordHash":"$6$salt$hashed-password","wifi":{"ssid":"Lab WiFi","passphrase":"wrong-password"}}
EOF
rm -f "$state_dir/provision.state"
touch "$fail_checkpoint"
if LUCIA_MANAGER_OVERRIDE="$work_dir/lucia.ApplianceManager" \
    LUCIA_NMCLI_PATH="$work_dir/nmcli" \
    LUCIA_NM_RUNTIME_PROFILE_PATH="$work_dir/runtime-lucia-home.nmconnection" \
    LUCIA_INSTALLER_STATE_DIR="$state_dir" \
    LUCIA_TEST_FAIL_CHECKPOINT="$fail_checkpoint" \
    LUCIA_TEST_NMCLI_LOG="$nmcli_log" \
    LUCIA_TARGET_LUCIA_ROOT="$target_lucia_root" \
    LUCIA_TARGET_ROOT="$target_root" \
        "$provision" /dev/disk/by-id/nvme-lab \
        2>"$work_dir/checkpoint-failure.log"; then
    echo "Failed Wi-Fi checkpoint completed provisioning" >&2
    exit 1
fi
[[ -e "$state_dir/provisioning.json" ]]
[[ ! -e "$state_dir/provision.state" ]]
grep -q '"failureKind":"wifi"' "$state_dir/progress.json"
grep -q '"message":"Home Wi-Fi could not connect' "$state_dir/progress.json"
! grep -q 'wrong-password' "$state_dir/progress.json"
[[ ! -e "$work_dir/runtime-lucia-home.nmconnection" ]]
[[ "$(grep -c '^--wait 30 connection up id lucia-setup ifname wlan0$' \
    "$nmcli_log")" -eq 2 ]]

echo "PASS: failed Wi-Fi validation keeps setup ready for retry"
