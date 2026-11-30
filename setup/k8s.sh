#!/usr/bin/env bash
set -euo pipefail

cluster=wharf
k3d_version=v5.9.0
kubectl_version=v1.37.3
k3s_image=rancher/k3s:v1.37.2-k3s1
bin_dir="$HOME/.local/bin"
config="$HOME/.kube/config"

if [[ ${1:-} == "-h" || ${1:-} == "--help" ]]; then
  echo "Usage: ./setup/k8s.sh"
  echo "Install missing k3d and kubectl in ~/.local/bin and create a local single-node cluster."
  exit 0
fi
if (( $# != 0 )); then
  echo "Error: unexpected arguments; use --help." >&2
  exit 1
fi

for command in curl docker jq sha256sum; do
  if ! command -v "$command" >/dev/null; then
    echo "Error: $command is required." >&2
    exit 1
  fi
done
if [[ $(uname -s) != Linux ]]; then
  echo "Error: this setup supports Linux only." >&2
  exit 1
fi
case $(uname -m) in
  x86_64) arch=amd64 ;;
  aarch64) arch=arm64 ;;
  *) echo "Error: unsupported architecture: $(uname -m)" >&2; exit 1 ;;
esac
docker info >/dev/null

tmp_dir=$(mktemp -d)
install_tmp=
cleanup() {
  if [[ -n $install_tmp ]]; then rm -f -- "$install_tmp"; fi
  rm -f -- "$tmp_dir/k3d" "$tmp_dir/kubectl"
  rmdir -- "$tmp_dir"
}
trap cleanup EXIT
export PATH="$bin_dir:$PATH"
previous_kubeconfig=${KUBECONFIG:-}
export KUBECONFIG="$config"

install_tool() {
  local name=$1 url=$2 checksum=$3
  if command -v "$name" >/dev/null; then
    echo "Using existing $name: $(command -v "$name")"
    return
  fi
  if [[ -e "$bin_dir/$name" || -L "$bin_dir/$name" ]]; then
    echo "Error: $bin_dir/$name already exists but is not executable." >&2
    exit 1
  fi
  mkdir -p "$bin_dir"
  curl -fsSL "$url" -o "$tmp_dir/$name"
  if [[ ! $checksum =~ ^[0-9a-f]{64}$ ]]; then
    echo "Error: invalid $name checksum." >&2
    exit 1
  fi
  printf '%s  %s\n' "$checksum" "$tmp_dir/$name" | sha256sum -c
  install_tmp=$(mktemp "$bin_dir/.$name.XXXXXX")
  install -m 0755 "$tmp_dir/$name" "$install_tmp"
  if ! ln "$install_tmp" "$bin_dir/$name"; then
    echo "Error: could not install $name without overwriting an existing file." >&2
    exit 1
  fi
  rm -f -- "$install_tmp"
  install_tmp=
}

if ! command -v k3d >/dev/null; then
  k3d_base="https://github.com/k3d-io/k3d/releases/download/$k3d_version"
  k3d_checksum=$(curl -fsSL "$k3d_base/checksums.txt" | awk -v file="_dist/k3d-linux-$arch" '$2 == file { print $1 }')
  install_tool k3d "$k3d_base/k3d-linux-$arch" "$k3d_checksum"
fi

if ! command -v kubectl >/dev/null; then
  kubectl_base="https://dl.k8s.io/release/$kubectl_version/bin/linux/$arch"
  kubectl_checksum=$(curl -fsSL "$kubectl_base/kubectl.sha256")
  install_tool kubectl "$kubectl_base/kubectl" "$kubectl_checksum"
fi

clusters=$(k3d cluster list -o json)
if ! jq -e 'type == "array"' <<<"$clusters" >/dev/null; then
  echo "Error: invalid k3d cluster list." >&2
  exit 1
fi
if jq -e --arg name "$cluster" 'any(.[]; .name == $name)' <<<"$clusters" >/dev/null; then
  echo "Error: k3d cluster '$cluster' already exists; it will not be changed." >&2
  exit 1
fi

kubeconfig=$(kubectl --kubeconfig "$config" config view -o json)
if ! jq -e 'type == "object"' <<<"$kubeconfig" >/dev/null; then
  echo "Error: invalid kubeconfig at $config." >&2
  exit 1
fi
if jq -e --arg name "k3d-$cluster" --arg context "$cluster" \
  'any(.contexts[]?; .name == $name or .name == $context) or
   any(.clusters[]?; .name == $name) or any(.users[]?; .name == ("admin@" + $name))' \
  <<<"$kubeconfig" >/dev/null; then
  echo "Error: $config already contains conflicting entries for $cluster or k3d-$cluster." >&2
  exit 1
fi

mkdir -p "$HOME/.kube"
umask 077
echo "Creating k3d cluster '$cluster' with one node..."
if ! k3d cluster create "$cluster" --servers 1 --agents 0 \
  --image "$k3s_image" --api-port 127.0.0.1:random --wait --timeout 5m \
  --k3s-arg "--disable=traefik@server:0" \
  --k3s-arg "--kubelet-arg=pod-max-pids=1024@server:0" \
  --kubeconfig-update-default=true --kubeconfig-switch-context=true --no-rollback; then
  echo "Error: cluster creation failed; inspect k3d cluster '$cluster' before retrying." >&2
  exit 1
fi

if ! kubectl --kubeconfig "$config" config rename-context "k3d-$cluster" "$cluster"; then
  echo "Error: could not rename the cluster context to $cluster; inspect $config." >&2
  exit 1
fi

if ! kubectl --kubeconfig "$config" --context="$cluster" get nodes -o json | jq -e '.items | length == 1' >/dev/null; then
  echo "Error: could not verify that the cluster contains exactly one node." >&2
  exit 1
fi
if ! kubectl --kubeconfig "$config" --context="$cluster" wait --for=condition=Ready node --all --timeout=180s; then
  echo "Error: the node did not become ready; inspect cluster '$cluster' using $config." >&2
  exit 1
fi
if ! kubectl --kubeconfig "$config" --context="$cluster" \
  get --raw "/api/v1/nodes/k3d-$cluster-server-0/proxy/configz" |
  jq -e '.kubeletconfig.podPidsLimit == 1024' >/dev/null; then
  echo "Error: could not verify the node's 1024-PID pod limit; inspect cluster '$cluster'." >&2
  exit 1
fi
kubectl --kubeconfig "$config" --context="$cluster" get nodes -o wide
echo "Cluster ready. Current context in $config: $cluster"
if [[ -n $previous_kubeconfig && $previous_kubeconfig != "$config" ]]; then
  echo "Your shell has KUBECONFIG set; unset it to use $config by default."
fi
echo "Ensure $bin_dir is on your PATH to use installed tools in a new shell."
