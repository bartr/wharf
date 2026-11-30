import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


SCRIPT = Path(__file__).resolve().parents[1] / "setup" / "k8s.sh"

K3D = """#!/usr/bin/env bash
echo "k3d $*" >> "$CALLS"
if [[ $1 == cluster && $2 == list ]]; then
  echo "$CLUSTERS"
elif [[ $1 == cluster && $2 == create ]]; then
  if [[ ${CREATE_STATUS:-0} != 0 ]]; then exit "$CREATE_STATUS"; fi
  if [[ -f $KUBECONFIG ]]; then
    jq -c . "$KUBECONFIG"
  else
    echo '{}'
  fi | jq '.contexts += [{"name":"k3d-wharf"}] |
          .clusters += [{"name":"k3d-wharf"}] |
          .users += [{"name":"admin@k3d-wharf"}] |
          ."current-context" = "k3d-wharf"' > "$KUBECONFIG.tmp"
  mv "$KUBECONFIG.tmp" "$KUBECONFIG"
fi
"""

KUBECTL = """#!/usr/bin/env bash
echo "kubectl $*" >> "$CALLS"
if [[ $3 == config && $4 == view ]]; then
  if [[ -f $2 ]]; then jq -c . "$2"; else echo '{}'; fi
elif [[ $3 == config && $4 == rename-context ]]; then
  if [[ ${RENAME_STATUS:-0} != 0 ]]; then exit "$RENAME_STATUS"; fi
  jq '.contexts |= map(if .name == "k3d-wharf" then .name = "wharf" else . end) |
      if ."current-context" == "k3d-wharf" then ."current-context" = "wharf" else . end' "$2" > "$2.tmp"
  mv "$2.tmp" "$2"
elif [[ $4 == get && $5 == nodes && $7 == json ]]; then
  echo "$NODE_JSON"
elif [[ $4 == wait ]]; then
  exit "${WAIT_STATUS:-0}"
fi
"""

CURL = """#!/usr/bin/env bash
url=$2
case "$url" in
  */checksums.txt) echo "$K3D_CHECKSUM  _dist/k3d-linux-$ARCH" ;;
  */kubectl.sha256) echo "$KUBECTL_CHECKSUM" ;;
  */k3d-linux-*) cp "$K3D_SOURCE" "$4" ;;
  */kubectl) cp "$KUBECTL_SOURCE" "$4" ;;
  *) echo "Unexpected URL: $url" >&2; exit 1 ;;
esac
"""


class K8sSetupTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        root = Path(self.tmp.name)
        self.home = root / "home"
        self.home.mkdir()
        self.bin = root / "bin"
        self.bin.mkdir()
        for name in (
            "bash", "uname", "jq", "sha256sum", "mkdir", "mktemp", "awk",
            "install", "ln", "chmod", "rm", "rmdir", "cp", "mv",
        ):
            os.symlink(shutil.which(name), self.bin / name)
        self.write_executable(self.bin / "docker", '#!/usr/bin/env bash\nexit 0\n')
        self.write_executable(self.bin / "curl", CURL)
        self.k3d_source = root / "k3d-source"
        self.kubectl_source = root / "kubectl-source"
        self.k3d_source.write_text(K3D)
        self.kubectl_source.write_text(KUBECTL)
        self.calls = root / "calls"
        self.config = self.home / ".kube" / "config"
        arch = subprocess.check_output(["uname", "-m"], text=True).strip()
        self.env = {
            **os.environ,
            "HOME": str(self.home),
            "PATH": str(self.bin),
            "CALLS": str(self.calls),
            "CLUSTERS": "[]",
            "NODE_JSON": '{"items":[{}]}',
            "KUBECONFIG": str(root / "existing-kubeconfig"),
            "K3D_SOURCE": str(self.k3d_source),
            "KUBECTL_SOURCE": str(self.kubectl_source),
            "K3D_CHECKSUM": hashlib.sha256(K3D.encode()).hexdigest(),
            "KUBECTL_CHECKSUM": hashlib.sha256(KUBECTL.encode()).hexdigest(),
            "ARCH": {"x86_64": "amd64", "aarch64": "arm64"}[arch],
        }

    @staticmethod
    def write_executable(path, content):
        path.write_text(content)
        path.chmod(0o755)

    def run_setup(self):
        return subprocess.run(
            [str(SCRIPT)], env=self.env, text=True, capture_output=True, check=False
        )

    def use_existing_tools(self):
        self.write_executable(self.bin / "k3d", K3D)
        self.write_executable(self.bin / "kubectl", KUBECTL)

    def test_installs_tools_and_merges_default_config(self):
        self.config.parent.mkdir()
        self.config.write_text('{"contexts":[{"name":"other"}],"current-context":"other"}')
        original_config = Path(self.env["KUBECONFIG"])
        original_config.write_text("unchanged")
        result = self.run_setup()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertTrue((self.home / ".local/bin/k3d").is_file())
        self.assertTrue((self.home / ".local/bin/kubectl").is_file())
        self.assertIn('"name": "other"', self.config.read_text())
        self.assertIn('"current-context": "wharf"', self.config.read_text())
        self.assertEqual(self.config.stat().st_mode & 0o777, 0o600)
        self.assertEqual(original_config.read_text(), "unchanged")
        calls = self.calls.read_text()
        self.assertIn("--servers 1 --agents 0", calls)
        self.assertIn("--api-port 127.0.0.1:random", calls)
        self.assertIn("--k3s-arg --disable=traefik@server:0", calls)
        self.assertIn("--kubeconfig-update-default=true", calls)
        self.assertIn("--kubeconfig-switch-context=true", calls)
        self.assertIn(f"kubectl --kubeconfig {self.config} config rename-context k3d-wharf wharf", calls)
        self.assertIn(f"kubectl --kubeconfig {self.config} --context=wharf wait", calls)
        self.assertIn("unset it", result.stdout)

    def test_checksum_failure_prevents_cluster_creation(self):
        self.env["K3D_CHECKSUM"] = "0" * 64
        result = self.run_setup()
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse((self.home / ".local/bin/k3d").exists())
        self.assertFalse(self.calls.exists())

    def test_creates_missing_default_config(self):
        self.use_existing_tools()
        result = self.run_setup()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn('"current-context": "wharf"', self.config.read_text())

    def test_existing_cluster_and_config_entries_are_not_overwritten(self):
        self.use_existing_tools()
        self.config.parent.mkdir()
        self.env["CLUSTERS"] = '[{"name":"wharf"}]'
        result = self.run_setup()
        self.assertNotEqual(result.returncode, 0)
        self.assertNotIn("cluster create", self.calls.read_text())
        self.assertFalse(self.config.exists())

        self.env["CLUSTERS"] = "[]"
        for section, name in (
            ("contexts", "wharf"),
            ("contexts", "k3d-wharf"),
            ("clusters", "k3d-wharf"),
            ("users", "admin@k3d-wharf"),
        ):
            with self.subTest(section=section):
                original = f'{{"{section}":[{{"name":"{name}"}}]}}'
                self.config.write_text(original)
                result = self.run_setup()
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("already contains conflicting entries", result.stderr)
                self.assertEqual(self.config.read_text(), original)
                self.assertNotIn("cluster create", self.calls.read_text())

    def test_readiness_failure_is_reported_and_config_retained(self):
        self.use_existing_tools()
        self.env["WAIT_STATUS"] = "1"
        result = self.run_setup()
        self.assertNotEqual(result.returncode, 0)
        self.assertTrue(self.config.exists())
        self.assertIn("node did not become ready", result.stderr)
        self.assertNotIn("Cluster ready", result.stdout)

    def test_multiple_nodes_are_rejected(self):
        self.use_existing_tools()
        self.env["NODE_JSON"] = '{"items":[{},{}]}'
        result = self.run_setup()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("exactly one node", result.stderr)
        self.assertTrue(self.config.exists())
        self.assertNotIn(" wait ", self.calls.read_text())

    def test_creation_failure_retains_cluster_for_inspection(self):
        self.use_existing_tools()
        self.env["CREATE_STATUS"] = "1"
        result = self.run_setup()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("cluster creation failed", result.stderr)
        self.assertFalse(self.config.exists())
        self.assertNotIn("cluster delete", self.calls.read_text())

    def test_context_rename_failure_is_reported(self):
        self.use_existing_tools()
        self.env["RENAME_STATUS"] = "1"
        result = self.run_setup()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("could not rename the cluster context", result.stderr)
        self.assertIn('"current-context": "k3d-wharf"', self.config.read_text())
        self.assertNotIn(" wait ", self.calls.read_text())


if __name__ == "__main__":
    unittest.main()
