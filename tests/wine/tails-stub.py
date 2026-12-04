#!/usr/bin/env python3
"""Spike S3 stub: logs every raw request the price server sends and answers with REPLY_FILE's bytes.
usage: tails-stub.py <log file> <reply file> [port]   (the reply file is re-read for every request)"""
import socket, sys, datetime

log_path, reply_path = sys.argv[1], sys.argv[2]
port = int(sys.argv[3]) if len(sys.argv) > 3 else 80
srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
srv.bind(("127.0.0.1", port))
srv.listen(5)
while True:
    conn, _ = srv.accept()
    conn.settimeout(5)
    data = b""
    try:
        while b"\r\n\r\n" not in data:
            chunk = conn.recv(4096)
            if not chunk: break
            data += chunk
        head, _, body = data.partition(b"\r\n\r\n")
        length = next((int(l.split(b":")[1]) for l in head.split(b"\r\n") if l.lower().startswith(b"content-length:")), 0)
        while len(body) < length:
            chunk = conn.recv(4096)
            if not chunk: break
            body += chunk
        data = head + b"\r\n\r\n" + body
    except socket.timeout:
        pass
    reply = open(reply_path, "rb").read()
    with open(log_path, "ab") as f:
        f.write(f"==== {datetime.datetime.now().isoformat()} request ({len(data)} bytes)\n".encode())
        f.write(data + b"\n==== reply\n" + reply + b"\n")
    conn.sendall(reply)
    conn.close()
