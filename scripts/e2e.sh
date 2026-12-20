#!/usr/bin/env bash
# Сквозная проверка системы после `docker compose up --build`:
# успешная оплата, отказ, повторная доставка события (exactly-once) и параллельные заказы (CAS).
set -euo pipefail

GW=${GATEWAY_URL:-http://localhost:5000}
U=$(cat /proc/sys/kernel/random/uuid)
POOR=$(cat /proc/sys/kernel/random/uuid)
JSON='Content-Type: application/json'

json() { python3 -c "import sys,json; print(json.load(sys.stdin)$1)"; }
order() { # userId customerName amount -> orderId
  curl -sf -X POST "$GW/api/orders" -H "$JSON" \
    -d "{\"userId\":\"$1\",\"customerName\":\"$2\",\"items\":[{\"productName\":\"Item\",\"quantity\":1,\"unitPrice\":$3}]}" | json "['id']"
}
status() { curl -sf "$GW/api/orders/$1?userId=$2" | json "['status']"; }
balance() { curl -sf "$GW/api/accounts/$1" | python3 -c "import sys,json; print('%.2f' % json.load(sys.stdin)['balance'])"; }
wait_final() { # orderId userId -> final status
  for _ in $(seq 1 30); do
    s=$(status "$1" "$2"); [ "$s" != "1" ] && { echo "$s"; return; }; sleep 1
  done; echo "timeout"
}
check() { [ "$2" == "$3" ] && echo "OK   $1 ($2)" || { echo "FAIL $1: ожидалось $3, получено $2"; exit 1; }; }

echo "Пользователь: $U"
curl -sf -X POST "$GW/api/accounts" -H "$JSON" -d "{\"userId\":\"$U\",\"initialBalance\":0}" >/dev/null
curl -sf -X POST "$GW/api/accounts/$U/deposits" -H "$JSON" -d '{"amount":1000}' >/dev/null
check "баланс после пополнения" "$(balance "$U")" "1000.00"

o1=$(order "$U" "Ivan" 300)
check "заказ оплачен (2 = Paid)" "$(wait_final "$o1" "$U")" "2"
check "баланс после оплаты" "$(balance "$U")" "700.00"

o2=$(order "$U" "Ivan" 5000)
check "заказ дороже баланса (3 = PaymentFailed)" "$(wait_final "$o2" "$U")" "3"
o3=$(order "$POOR" "Ivan" 10)
check "заказ без счёта (3 = PaymentFailed)" "$(wait_final "$o3" "$POOR")" "3"
check "баланс не изменился" "$(balance "$U")" "700.00"

echo "Параллельно: 10 заказов по 100 при балансе 700"
tmp=$(mktemp -d)
for i in $(seq 1 10); do order "$U" "Ivan" 100 > "$tmp/$i" & done
wait
paid=0
for f in "$tmp"/*; do [ "$(wait_final "$(cat "$f")" "$U")" == "2" ] && paid=$((paid+1)); done
rm -rf "$tmp"
check "оплачено заказов" "$paid" "7"
check "баланс после параллельных списаний" "$(balance "$U")" "0.00"

echo "Повторная доставка orders.created для уже оплаченного заказа"
if command -v docker >/dev/null; then
  docker compose exec -T postgres psql -U postgres -d vyshmarket_orders -qc \
    "INSERT INTO order_outbox (id, order_id, payload, created_at)
     SELECT gen_random_uuid(), order_id, payload, now() FROM order_outbox WHERE order_id = '$o1';" >/dev/null
  curl -sf -X POST "$GW/api/accounts/$U/deposits" -H "$JSON" -d '{"amount":300}' >/dev/null
  sleep 6
  check "повторное событие не списало деньги" "$(balance "$U")" "300.00"
  dup=$(docker compose exec -T postgres psql -U postgres -d vyshmarket_payments -tAc \
    "SELECT count(*) FROM payments WHERE order_id = '$o1';")
  check "платежей по заказу" "$dup" "1"
fi

echo "Все проверки пройдены."
