#!/bin/bash
# One-time hardening and preparation of a fresh Ubuntu 24.04 LTS droplet for MurimiOS.
# Use it as the droplet's User Data (cloud-init runs scripts that start with #!) or run it
# as root over SSH. Set DEPLOY_SSH_PUBLIC_KEY first (the key the release workflow uses).
#
# What it does: firewall (22, 80, 443 only), SSH keys only, unattended security updates,
# Docker Engine with log rotation, a `deploy` user, /opt/murimios, a 2 GB swap file and a
# systemd timer that takes an encrypted backup every 6 hours.
set -euo pipefail

DEPLOY_SSH_PUBLIC_KEY="${DEPLOY_SSH_PUBLIC_KEY:-}"   # e.g. "ssh-ed25519 AAAA... github-actions-deploy"
DEPLOY_USER="${DEPLOY_USER:-deploy}"
BACKUP_SCHEDULE="${BACKUP_SCHEDULE:-*-*-* 00/6:15:00}" # systemd OnCalendar, UTC

[ "$(id -u)" -eq 0 ] || { echo "run as root" >&2; exit 1; }
[ -n "$DEPLOY_SSH_PUBLIC_KEY" ] || { echo "set DEPLOY_SSH_PUBLIC_KEY" >&2; exit 1; }
export DEBIAN_FRONTEND=noninteractive
timedatectl set-timezone UTC

# --- Packages and unattended security updates ----------------------------------------
apt-get update -q
apt-get -y -q upgrade
apt-get -y -q install ca-certificates curl gnupg ufw unattended-upgrades rsync
cat > /etc/apt/apt.conf.d/20auto-upgrades <<'CONF'
APT::Periodic::Update-Package-Lists "1";
APT::Periodic::Unattended-Upgrade "1";
APT::Periodic::AutocleanInterval "7";
CONF
cat > /etc/apt/apt.conf.d/52murimios-unattended <<'CONF'
// Security updates only. Reboots stay manual so a kernel update never interrupts a restore
// or migration; check /var/run/reboot-required weekly (docs/deployment.md).
Unattended-Upgrade::Allowed-Origins { "${distro_id}:${distro_codename}-security"; };
Unattended-Upgrade::Automatic-Reboot "false";
CONF

# --- Docker Engine from Docker's repository, with log rotation ------------------------
install -m 0755 -d /etc/apt/keyrings
curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
chmod a+r /etc/apt/keyrings/docker.asc
. /etc/os-release
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu ${VERSION_CODENAME} stable" \
  > /etc/apt/sources.list.d/docker.list
apt-get update -q
apt-get -y -q install docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
install -m 0644 /dev/stdin /etc/docker/daemon.json <<'CONF'
{
  "log-driver": "json-file",
  "log-opts": { "max-size": "20m", "max-file": "5" },
  "live-restore": true,
  "no-new-privileges": true
}
CONF
systemctl enable docker
systemctl restart docker

# --- Deploy user and SSH: keys only ---------------------------------------------------
id "$DEPLOY_USER" >/dev/null 2>&1 || useradd --create-home --shell /bin/bash "$DEPLOY_USER"
# Membership of the docker group is root-equivalent; this user exists only for releases.
usermod -aG docker "$DEPLOY_USER"
install -d -m 700 -o "$DEPLOY_USER" -g "$DEPLOY_USER" "/home/$DEPLOY_USER/.ssh"
printf '%s\n' "$DEPLOY_SSH_PUBLIC_KEY" > "/home/$DEPLOY_USER/.ssh/authorized_keys"
chown "$DEPLOY_USER:$DEPLOY_USER" "/home/$DEPLOY_USER/.ssh/authorized_keys"
chmod 600 "/home/$DEPLOY_USER/.ssh/authorized_keys"
cat > /etc/ssh/sshd_config.d/10-murimios.conf <<'CONF'
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin prohibit-password
PubkeyAuthentication yes
X11Forwarding no
MaxAuthTries 3
CONF
sshd -t
systemctl reload ssh || systemctl reload sshd

# --- Firewall: SSH, HTTP, HTTPS (and HTTP/3) only --------------------------------------
# Docker publishes only Caddy's 80/443; PostgreSQL, RabbitMQ and ClamAV have no host ports.
ufw default deny incoming
ufw default allow outgoing
ufw allow 22/tcp
ufw allow 80/tcp
ufw allow 443/tcp
ufw allow 443/udp
ufw --force enable

# --- Swap: headroom for ClamAV signature reloads ---------------------------------------
if ! swapon --show | grep -q /swapfile; then
  fallocate -l 2G /swapfile && chmod 600 /swapfile && mkswap /swapfile && swapon /swapfile
  echo '/swapfile none swap sw 0 0' >> /etc/fstab
  sysctl -w vm.swappiness=10 && echo 'vm.swappiness=10' > /etc/sysctl.d/90-murimios.conf
fi

# --- Application directory -------------------------------------------------------------
install -d -m 750 -o "$DEPLOY_USER" -g "$DEPLOY_USER" /opt/murimios /opt/murimios/deploy /opt/murimios/docker

# --- Scheduled backups -----------------------------------------------------------------
cat > /etc/systemd/system/murimios-backup.service <<CONF
[Unit]
Description=MurimiOS encrypted database and key-ring backup
Wants=docker.service
After=docker.service

[Service]
Type=oneshot
User=$DEPLOY_USER
WorkingDirectory=/opt/murimios/deploy
ExecStart=/opt/murimios/deploy/scripts/backup.sh
CONF
cat > /etc/systemd/system/murimios-backup.timer <<CONF
[Unit]
Description=Run the MurimiOS backup on a schedule

[Timer]
OnCalendar=$BACKUP_SCHEDULE
Persistent=true
RandomizedDelaySec=5min

[Install]
WantedBy=timers.target
CONF
systemctl daemon-reload
# Enabled after the first deploy, once deploy/.env and backup-public.asc exist:
#   systemctl enable --now murimios-backup.timer

echo "Droplet prepared. Next: docs/deployment.md, section 'First-time setup', step 4."
