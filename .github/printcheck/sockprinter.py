# THROWAWAY (milestone 4.7 print check): a printer on 127.0.0.1:9100 (AppSocket) that writes every connection to a new file.
import os
import socket
import sys

out = sys.argv[1]
os.makedirs(out, exist_ok=True)
server = socket.socket()
server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
server.bind(("127.0.0.1", 9100))
server.listen(5)
n = 0
while True:
    conn, _ = server.accept()
    n += 1
    part = os.path.join(out, f".job{n:03d}.part")
    with open(part, "wb") as f:
        while True:
            data = conn.recv(65536)
            if not data:
                break
            f.write(data)
    conn.close()
    os.rename(part, os.path.join(out, f"job{n:03d}.pdf"))
