#!/bin/sh
set -eu

mount -o remount,rw /sys/fs/cgroup

# cgroup v2 forbids enabling controllers for children while the cgroup itself holds processes.
mkdir -p /sys/fs/cgroup/supervisor
echo $$ > /sys/fs/cgroup/supervisor/cgroup.procs
echo "+cpu +memory +pids" > /sys/fs/cgroup/cgroup.subtree_control

# Runs share this network namespace: only public addresses are reachable, never the host or a neighbour container.
# Root is the server alone, whose relay reaches Tower on the private network; runs are uid 65534.
iptables -A OUTPUT -o lo -j ACCEPT
iptables -A OUTPUT -m conntrack --ctstate ESTABLISHED,RELATED -j ACCEPT
iptables -A OUTPUT -m owner --uid-owner 0 -j ACCEPT
for range in 10.0.0.0/8 172.16.0.0/12 192.168.0.0/16 169.254.0.0/16 100.64.0.0/10; do
    iptables -A OUTPUT -d "$range" -j REJECT
done
ip6tables -A OUTPUT -o lo -j ACCEPT
ip6tables -A OUTPUT -m conntrack --ctstate ESTABLISHED,RELATED -j ACCEPT
ip6tables -A OUTPUT -m owner --uid-owner 0 -j ACCEPT
for range in fc00::/7 fe80::/10; do
    ip6tables -A OUTPUT -d "$range" -j REJECT
done

mkdir -p /run/sandbox /srv/pairs /srv/jobs

exec python3 /opt/sandbox/server.py
