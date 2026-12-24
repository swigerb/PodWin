# PodWin sandbox HTTPS relay (PWRP/1). Sent by PodWin; not a configuration file.
import os, select, socket, struct, sys, time
MAX_PAYLOAD, INITIAL_WINDOW, STREAM_CAP, DRAIN_SECONDS = 16384, 131072, 64, 30
REASONS = {
 "Ok": 0, "NotAllowed": 1, "PortNotAllowed": 2, "IpLiteral": 3, "InvalidName": 4,
 "NonPublicAddress": 5, "ResolveFailed": 6, "ConnectFailed": 7, "StreamLimit": 8,
 "ByteLimit": 9, "SniMismatch": 10, "NotTls": 11, "IdleTimeout": 12, "PlainHttp": 13,
 "BadRequest": 14, "RelayShutdown": 15, "DestinationError": 16, "EchRefused": 17,
 "ListenFailed": 18, "ProtocolError": 19}
RESPONSES = {
 1: ("403 Forbidden", "NotAllowed", "PodWin blocked this connection: the host is not an allowed destination for this sandbox. Only the person who uses this PC can allow it, in PodWin settings, for new sandboxes."),
 2: ("403 Forbidden", "PortNotAllowed", "PodWin allows only port 443."),
 3: ("403 Forbidden", "IpLiteral", "PodWin allows host names only, not IP addresses."),
 4: ("403 Forbidden", "InvalidName", "PodWin couldn't read that host name."),
 5: ("403 Forbidden", "NonPublicAddress", "PodWin blocked this connection: the host name resolves to a private or reserved address."),
 6: ("502 Bad Gateway", "ResolveFailed", "PodWin couldn't resolve that host name."),
 7: ("502 Bad Gateway", "ConnectFailed", "PodWin couldn't connect to that destination."),
 8: ("503 Service Unavailable", "StreamLimit", "PodWin is at its connection limit for this sandbox. Try again shortly."),
 9: ("503 Service Unavailable", "ByteLimit", "This sandbox has used its network data allowance."),
 15: ("503 Service Unavailable", "RelayShutdown", "PodWin's network relay is shutting down."),
 13: ("403 Forbidden", "PlainHttp", "PodWin allows only HTTPS through CONNECT to approved destinations."),
 14: ("400 Bad Request", "BadRequest", "PodWin couldn't read that proxy request.")}
class InvalidHostFrame(Exception):
 pass
def frame(kind, stream, payload=b""):
 return struct.pack("!BBHI", kind, 0, len(payload), stream) + payload
def http_response(reason):
 status, name, body = RESPONSES[reason]
 body = (body + "\n").encode("ascii")
 head = ("HTTP/1.1 %s\r\nX-PodWin-Reason: %s\r\nContent-Type: text/plain\r\n"
         "Content-Length: %d\r\nConnection: close\r\n\r\n") % (status, name, len(body))
 return head.encode("ascii") + body
class Relay:
 def __init__(self, listener, port):
  self.listener, self.port, self.clients = listener, port, []
  self.streams, self.next_stream = {}, 1
  self.host_input, self.host_output, self.ready = bytearray(), bytearray(), False
  hello = b"PWRP" + struct.pack("!BBBBHI", 1, 2, 1, 0, port, os.getpid())
  self.host_output.extend(frame(1, 0, hello))
 def send_frame(self, kind, stream=0, payload=b""):
  self.host_output.extend(frame(kind, stream, payload))
 def drop(self, client, notify=False):
  if notify and client["id"] is not None: self.send_frame(7, client["id"], bytes((REASONS["DestinationError"],)))
  if client in self.clients: self.clients.remove(client)
  if client["id"] is not None: self.streams.pop(client["id"], None)
  try: client["socket"].close()
  except Exception: pass
 def queue_client(self, client, data, credit=False, close=False):
  client["output"].append([bytearray(data), credit])
  client["close_after"] = close; client["phase"] = "reply" if close else client["phase"]
 def reject(self, client, reason):
  self.queue_client(client, http_response(reason), close=True)
  self.send_frame(8, 0, bytes((reason,)))
 def accept(self):
  sock = self.listener.accept()[0]; sock.setblocking(False)
  client = {"socket": sock, "phase": "head", "request": bytearray(),
            "started": time.monotonic(), "id": None, "tail": b"", "window": INITIAL_WINDOW, "receive": INITIAL_WINDOW,
            "output": [], "close_after": False, "host_close": False,
            "client_close": False, "close_sent": False, "drain_at": None}
  self.clients.append(client)
  if len(self.clients) > STREAM_CAP: self.reject(client, REASONS["StreamLimit"])
 def parse_request(self, client):
  request = bytes(client["request"])
  end = request.find(b"\r\n\r\n")
  if end < 0:
   if len(request) > 8192: self.reject(client, REASONS["BadRequest"])
   return
  if end > 8192:
   self.reject(client, REASONS["BadRequest"]); return
  client["tail"] = request[end + 4:end + 4 + MAX_PAYLOAD]
  words = request[:end].split(b"\r\n", 1)[0].split()
  target = words[1] if len(words) >= 2 else b""
  if not words or words[0] != b"CONNECT":
   reason = REASONS["PlainHttp"] if target.lower().startswith(b"http://") else REASONS["BadRequest"]
   self.reject(client, reason); return
  if len(words) != 3:
   self.reject(client, REASONS["BadRequest"]); return
  colon = target.rfind(b":"); host = target[:colon] if colon >= 0 else b""
  port = target[colon + 1:] if colon >= 0 else b""
  if host[:1] == b"[" and host[-1:] == b"]": host = host[1:-1]
  valid = (1 <= len(host) <= 253 and all(33 <= x <= 126 for x in host)
           and port and all(48 <= x <= 57 for x in port))
  number = int(port) if valid else -1
  if not valid or number > 65535:
   self.reject(client, REASONS["BadRequest"]); return
  if self.next_stream > 2147483647:
   self.reject(client, REASONS["StreamLimit"]); return
  client["id"], self.next_stream = self.next_stream, self.next_stream + 1
  self.streams[client["id"]] = client; client["phase"] = "opening"
  self.send_frame(2, client["id"], struct.pack("!HB", number, len(host)) + host)

 def host_hello(self, kind, stream, payload):
  expected = b"PWRP" + struct.pack("!BBBBHI", 1, 1, 0, 0, self.port, 0)
  if kind != 1 or stream != 0 or payload != expected: raise InvalidHostFrame
  self.ready = True

 def host_frame(self, kind, stream, payload):
  if not self.ready:
   self.host_hello(kind, stream, payload); return
  if kind not in (3, 4, 5, 6, 7, 9) or (kind == 9) != (stream == 0):
   raise InvalidHostFrame
  if kind == 9:
   if len(payload) != 1 or payload[0] > 19: raise InvalidHostFrame
   return 0
  client = self.streams.get(stream)
  if client is None:
   if stream < self.next_stream: return None
   raise InvalidHostFrame
  if kind == 3:
   if len(payload) != 1 or payload[0] > 19 or client["phase"] != "opening":
    raise InvalidHostFrame
   reason = payload[0]
   if reason == REASONS["Ok"]:
    client["phase"] = "relay"
    self.queue_client(client, b"HTTP/1.1 200 Connection Established\r\n\r\n")
    if client["tail"]:
     self.send_frame(4, stream, client["tail"])
     client["window"] -= len(client["tail"]); client["tail"] = b""
   else:
    self.streams.pop(stream, None); client["id"] = None
    self.queue_client(client, http_response(reason), close=True)
  elif kind == 4:
   if not 1 <= len(payload) <= MAX_PAYLOAD or client["phase"] != "relay" or len(payload) > client["receive"]:
    raise InvalidHostFrame
   client["output"].append([bytearray(payload), True]); client["receive"] -= len(payload)
  elif kind == 5:
   if len(payload) != 4: raise InvalidHostFrame
   amount = struct.unpack("!I", payload)[0]
   if not 1 <= amount <= 1073741824 or client["window"] + amount > 2147483647:
    raise InvalidHostFrame
   client["window"] += amount
  elif kind == 6:
   if len(payload) or client["host_close"]: raise InvalidHostFrame
   client["host_close"] = True; client["drain_at"] = time.monotonic() + DRAIN_SECONDS if client["client_close"] and client["output"] else None
   if not client["output"]:
    try: client["socket"].shutdown(socket.SHUT_WR)
    except OSError: self.drop(client, not client["client_close"])
    else: self.drop(client) if client["client_close"] else None
  elif kind == 7:
   if len(payload) != 1 or payload[0] > 19: raise InvalidHostFrame
   self.drop(client)
  return None

 def frames(self):
  while len(self.host_input) >= 8:
   kind, flags, size, stream = struct.unpack("!BBHI", self.host_input[:8])
   if flags or size > MAX_PAYLOAD or stream & 2147483648: raise InvalidHostFrame
   if len(self.host_input) < 8 + size: return None
   payload = bytes(self.host_input[8:8 + size]); del self.host_input[:8 + size]
   status = self.host_frame(kind, stream, payload)
   if status is not None: return status
  return None

 def read_host(self):
  data = os.read(0, MAX_PAYLOAD)
  if not data: return 0
  self.host_input.extend(data); return self.frames()

 def read_client(self, client):
  limit = MAX_PAYLOAD if client["phase"] == "head" else min(MAX_PAYLOAD, client["window"])
  data = client["socket"].recv(limit)
  if not data:
   client["client_close"] = True
   if client["id"] is not None and not client["close_sent"]:
    self.send_frame(6, client["id"]); client["close_sent"] = True; client["drain_at"] = time.monotonic() + DRAIN_SECONDS if client["host_close"] and client["output"] else None; self.drop(client) if client["host_close"] and not client["output"] else None
   elif client["phase"] == "head": self.drop(client)
   return
  if client["phase"] == "head":
   client["request"].extend(data); self.parse_request(client)
  elif client["phase"] == "relay":
   self.send_frame(4, client["id"], data); client["window"] -= len(data)

 def write_client(self, client):
  current = client["output"][0]; count = client["socket"].send(current[0])
  del current[0][:count]
  if current[1] and client["id"] is not None:
   self.send_frame(5, client["id"], struct.pack("!I", count)); client["receive"] += count
  if not current[0]: client["output"].pop(0)
  if not client["output"]:
   if client["close_after"]: self.drop(client)
   elif client["host_close"]:
    try: client["socket"].shutdown(socket.SHUT_WR)
    except OSError: self.drop(client, not client["client_close"])
    else: self.drop(client) if client["client_close"] else None

 def close_all(self):
  for client in list(self.clients): self.drop(client)
  self.listener.close()

 def run(self):
  os.set_blocking(0, False); os.set_blocking(1, False); self.listener.setblocking(False)
  try:
   while True:
    for client in list(self.clients):
     if client["drain_at"] and time.monotonic() >= client["drain_at"]: self.drop(client); continue
     if client["phase"] == "head" and time.monotonic() - client["started"] >= 10:
      self.reject(client, REASONS["BadRequest"])
    readers = [0]
    if self.ready: readers.append(self.listener)
    readers += [c["socket"] for c in list(self.clients) if not c["client_close"] and
                (c["phase"] == "head" or c["phase"] == "relay" and c["window"] > 0)]
    writers = ([1] if self.host_output else []) + [c["socket"] for c in list(self.clients) if c["output"]]
    readable, writable, unused = select.select(readers, writers, [], 0.25)
    if 0 in readable:
     status = self.read_host()
     if status is not None: return status
    if 1 in writable:
     count = os.write(1, self.host_output); del self.host_output[:count]
    for item in list(readable):
     if item == self.listener:
      try: self.accept()
      except BlockingIOError: pass
     elif item != 0:
      client = next((c for c in list(self.clients) if c["socket"] is item), None)
      if client is not None:
       try: self.read_client(client)
       except BlockingIOError: pass
       except (ConnectionError, OSError): self.drop(client, True)
    for client in list(self.clients):
     if client["socket"] in writable:
      try: self.write_client(client)
      except BlockingIOError: pass
      except (ConnectionError, OSError): self.drop(client, not (client["client_close"] and client["host_close"]))
  finally: self.close_all()
def main():
 if sys.version_info < (3, 6) or len(sys.argv) != 3 or sys.argv[1] != "pwrp1": sys.exit(3)
 text = sys.argv[2]
 if not text or any(x < "0" or x > "9" for x in text): sys.exit(3)
 port = int(text)
 if not 1024 <= port <= 65535: sys.exit(3)
 try:
  listener = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
  listener.bind(("127.0.0.1", port)); listener.listen(64)
 except Exception:
  try: listener.close()
  except Exception: pass
  try: os.write(1, frame(9, 0, bytes((REASONS["ListenFailed"],))))
  except Exception: pass
  sys.exit(2)
 code = Relay(listener, port).run()
 if code == 0: sys.exit(0)
 sys.exit(code)
try:
 main()
except InvalidHostFrame:
 sys.exit(3)
except SystemExit:
 raise
except BaseException:
 sys.exit(4)
