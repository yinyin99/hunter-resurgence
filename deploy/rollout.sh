#!/bin/sh
# Rolls the stack in the current folder (~/web: compose.yml, .env) out to the images of commit $1 and checks it: every container running, the website and the server answering through Caddy
# within $bound seconds of the start. Otherwise puts the WEB_TAG, SERVER_TAG and NATPT_TAG that ran before back, starts those and exits 1; unless the previous server refuses the database
# (the new one migrated it): then it starts the new images again and exits 1 saying whether the release is in place (docs/deploy.md, "Deploys").
set -u
bound=300 # seconds the server may take from its start to answering, as start_period in compose.yml: 80 to 100 s on the live data, more on the first start after a schema change
sha=${1:-}
case $sha in ''|*[!0-9a-f]*) echo "usage: rollout.sh <commit sha>" >&2; exit 2;; esac
domain=$(sed -n 's/^SITE_DOMAIN=//p' .env)
[ -n "$domain" ] || { echo "SITE_DOMAIN is not set in .env" >&2; exit 2; }
prev=$(grep -E '^(WEB|SERVER|NATPT)_TAG=' .env)
new=$(printf '%s\n' "WEB_TAG=$sha" "SERVER_TAG=$sha" "NATPT_TAG=$sha")

tags() { while IFS='=' read -r k v; do sed -i "s/^$k=.*/$k=$v/" .env; done; } # KEY=value lines on stdin
# the services that are not running (restarting, exited) or whose own health check says so
bad() { docker compose ps -a --format '{{.Service}} {{.State}} {{.Health}}' | awk '$2 != "running" || $3 == "starting" || $3 == "unhealthy" {print $1}'; }
# Caddy answers on this host with the site's Host header and its origin certificate (not trusted here): anything but a failed dial or Caddy's 502/503/504 counts
answers() { # host path
	code=$(curl -ks -o /dev/null -w '%{http_code}' --max-time 5 --resolve "$1:443:127.0.0.1" "https://$1$2") || return 1
	case $code in 000|502|503|504) return 1;; esac
}
healthy() { [ -z "$(bad)" ] && answers "$domain" / && answers "$domain" /stats/game && answers "play.$domain" /; } # the website, the server's own path, the game's direct host
# the new tags: up -d (it waits for the server's health check), the Caddy reload even when up -d failed (new images that answer late run with the new Caddyfile), then the checks every 5 s
start() {
	end=$(($(date +%s) + bound))
	timeout $((bound + 60)) docker compose up -d; up=$?
	docker compose exec -T caddy caddy reload --config /etc/caddy/Caddyfile || up=1
	[ "$up" = 0 ] || return 1
	until healthy; do [ "$(date +%s)" -lt "$end" ] || return 1; sleep 5; done
}
logs() { # the logs of the failed containers, before an up -d recreates them
	failed=$(bad | tr '\n' ' ')
	echo "::error::the roll-out of $sha is not healthy (${failed:-no container failed, the site does not answer})"
	# shellcheck disable=SC2086 # a list of service names
	docker compose logs --no-color --tail 30 ${failed:-web server caddy}
}

printf '%s\n' "$new" | tags
docker compose pull || { echo "::error::cannot pull the images of $sha: nothing changed"; printf '%s\n' "$prev" | tags; exit 1; }
if start; then
	docker image prune -f
	exit 0
fi
logs
# the previous server opens the database, the new one stopped so that its write lock waits for no one, and refuses one the new server migrated (Store.Migrate): no rollback could start then
printf '%s\n' "$prev" | tags
docker compose stop server
refused=$(timeout 120 docker compose run --rm --no-deps -T --entrypoint dotnet server-backup server.dll admin news list 2>&1 | grep -m1 'the database is from a newer server')
if [ -z "$refused" ]; then
	echo "::error::back to the previous images"
	docker compose up -d
	exit 1
fi
echo "::error::no rollback: the new server migrated the database and the previous one refuses it ($refused); starting the new images again"
printf '%s\n' "$new" | tags
if start; then
	echo "::error::the release $sha is in place and healthy after a second start; the first start's logs above say why it failed"
	exit 1
fi
logs
echo "::error::the release $sha is NOT in place: its server does not answer within $bound s, and the previous server refuses the migrated database. On the VPS, in ~/web:"
echo "  docker compose ps && docker compose logs --tail 100 server   # why the server does not start"
echo "  docker compose up -d && docker compose exec -T caddy caddy reload --config /etc/caddy/Caddyfile   # start the new images again once that is fixed"
echo "  back to the previous images only with the database copy from before the deploy: docs/deploy.md, \"Rollback\""
exit 1
