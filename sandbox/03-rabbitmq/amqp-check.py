"""Client AMQP minimal pour vérifier les permissions et la consommation, sans déclarer de topologie.

Usage :
  python amqp-check.py <amqp_uri> publish <exchange> <routing_key> <count>
  python amqp-check.py <amqp_uri> consume <queue> <max>
Affiche une ligne de résultat : OK ... ou REFUSED <code> <texte>.
"""
import json
import sys
import time
import uuid

import pika
from pika.exceptions import ChannelClosedByBroker

uri, action = sys.argv[1], sys.argv[2]
conn = pika.BlockingConnection(pika.URLParameters(uri))
ch = conn.channel()

try:
    if action == "publish":
        exchange, key, count = sys.argv[3], sys.argv[4], int(sys.argv[5])
        ch.confirm_delivery()
        start = time.perf_counter()
        for i in range(count):
            body = json.dumps({"itemId": str(uuid.uuid4()), "oldPrice": 120.0, "newPrice": 95.0})
            ch.basic_publish(
                exchange, key, body,
                pika.BasicProperties(delivery_mode=2, message_id=str(uuid.uuid4()),
                                     content_type="application/json"),
                mandatory=True,
            )
        print(f"OK publish {count} confirmed in {time.perf_counter() - start:.2f}s")
    elif action == "consume":
        queue, maximum = sys.argv[3], int(sys.argv[4])
        ch.basic_qos(prefetch_count=200)
        received = 0
        start = time.perf_counter()
        for method, _props, _body in ch.consume(queue, inactivity_timeout=3):
            if method is None:
                break
            ch.basic_ack(method.delivery_tag)
            received += 1
            if received >= maximum:
                break
        ch.cancel()
        elapsed = time.perf_counter() - start
        print(f"OK consume {received} acked in {elapsed:.2f}s")
except ChannelClosedByBroker as e:
    print(f"REFUSED {e.reply_code} {e.reply_text}")
finally:
    if conn.is_open:
        conn.close()
