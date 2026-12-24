# PodWin sandbox HTTPS relay (PWRP/1). Sent by PodWin; not a configuration file.
$SIG{__WARN__} = sub { }; $SIG{__DIE__} = sub { }; $SIG{PIPE} = 'IGNORE';
my $modules = eval {
 require IO::Socket::INET; require IO::Select; require POSIX; require Fcntl; 1
};
exit 3 unless $modules;
my $MAX_PAYLOAD = 16384; my $INITIAL_WINDOW = 131072;
my $STREAM_CAP = 64; my $DRAIN_SECONDS = 30;
my %REASONS = (
 Ok => 0, NotAllowed => 1, PortNotAllowed => 2, IpLiteral => 3, InvalidName => 4,
 NonPublicAddress => 5, ResolveFailed => 6, ConnectFailed => 7, StreamLimit => 8,
 ByteLimit => 9, SniMismatch => 10, NotTls => 11, IdleTimeout => 12, PlainHttp => 13,
 BadRequest => 14, RelayShutdown => 15, DestinationError => 16, EchRefused => 17,
 ListenFailed => 18, ProtocolError => 19
);
my %RESPONSES = (
 1 => ["403 Forbidden", "NotAllowed", "PodWin blocked this connection: the host is not an allowed destination for this sandbox. Only the person who uses this PC can allow it, in PodWin settings, for new sandboxes."],
 2 => ["403 Forbidden", "PortNotAllowed", "PodWin allows only port 443."],
 3 => ["403 Forbidden", "IpLiteral", "PodWin allows host names only, not IP addresses."],
 4 => ["403 Forbidden", "InvalidName", "PodWin couldn't read that host name."],
 5 => ["403 Forbidden", "NonPublicAddress", "PodWin blocked this connection: the host name resolves to a private or reserved address."],
 6 => ["502 Bad Gateway", "ResolveFailed", "PodWin couldn't resolve that host name."],
 7 => ["502 Bad Gateway", "ConnectFailed", "PodWin couldn't connect to that destination."],
 8 => ["503 Service Unavailable", "StreamLimit", "PodWin is at its connection limit for this sandbox. Try again shortly."],
 9 => ["503 Service Unavailable", "ByteLimit", "This sandbox has used its network data allowance."],
 15 => ["503 Service Unavailable", "RelayShutdown", "PodWin's network relay is shutting down."],
 13 => ["403 Forbidden", "PlainHttp", "PodWin allows only HTTPS through CONNECT to approved destinations."],
 14 => ["400 Bad Request", "BadRequest", "PodWin couldn't read that proxy request."]
);
sub invalid { die bless([], "InvalidHostFrame"); }
sub frame {
 my ($type, $stream, $payload) = @_; $payload = "" unless defined $payload;
 return pack("CCnN", $type, 0, length($payload), $stream) . $payload;
}
sub response {
 my ($reason) = @_; my ($status, $name, $body) = @{$RESPONSES{$reason}};
 $body .= "\n";
 return "HTTP/1.1 $status\r\nX-PodWin-Reason: $name\r\n"
      . "Content-Type: text/plain\r\nContent-Length: " . length($body)
      . "\r\nConnection: close\r\n\r\n$body";
}
sub nonblock {
 my ($handle) = @_; my $flags = fcntl($handle, Fcntl::F_GETFL(), 0);
 fcntl($handle, Fcntl::F_SETFL(), $flags | Fcntl::O_NONBLOCK());
}
sub main {
 exit 3 unless @ARGV == 2 && $ARGV[0] eq "pwrp1";
 my $port = $ARGV[1];
 exit 3 unless $port =~ /\A[0-9]+\z/ && $port >= 1024 && $port <= 65535;
 binmode(STDIN); binmode(STDOUT); nonblock(\*STDIN); nonblock(\*STDOUT);
 my $listener = IO::Socket::INET->new(
  LocalAddr => '127.0.0.1', LocalPort => $port, Proto => 'tcp',
  Listen => 64, Blocking => 0
 );
 unless ($listener) {
  my $frame = frame(9, 0, pack("C", $REASONS{ListenFailed}));
  syswrite(STDOUT, $frame, length($frame));
  exit 2;
 }
 my ($input, $output, $ready, $next) = ("", "", 0, 1);
 my (%streams, @clients);
 $output = frame(1, 0, pack("a4CCCCnN", "PWRP", 1, 2, 2, 0, $port, $$));
 my $enqueue_frame = sub {
  my ($type, $stream, $payload) = @_; $output .= frame($type, $stream, $payload);
 };
 my $drop = sub {
  my ($client, $notify) = @_; return unless grep { $_ == $client } @clients;
  $enqueue_frame->(7, $client->{id}, pack("C", $REASONS{DestinationError})) if $notify && defined $client->{id};
  @clients = grep { $_ != $client } @clients;
  delete $streams{$client->{id}} if defined $client->{id};
  close($client->{socket});
 };
 my $queue_client = sub {
  my ($client, $data, $credit, $close) = @_;
  push @{$client->{output}}, [$data, $credit ? 1 : 0];
   $client->{close_after} = $close ? 1 : 0; $client->{phase} = "reply" if $close;
 };
 my $reject = sub {
  my ($client, $reason) = @_; $queue_client->($client, response($reason), 0, 1);
  $enqueue_frame->(8, 0, pack("C", $reason));
 };
 my $accept = sub {
  my $socket = $listener->accept(); return unless $socket;
  nonblock($socket);
  my $client = {
   socket => $socket, phase => "head", request => "", started => time,
   id => undef, tail => "", window => $INITIAL_WINDOW, receive => $INITIAL_WINDOW,
   output => [], close_after => 0, host_close => 0, client_close => 0, close_sent => 0, drain_at => 0
  };
  push @clients, $client;
  $reject->($client, $REASONS{StreamLimit}) if @clients > $STREAM_CAP;
 };
 my $parse_request = sub {
  my ($client) = @_; my $request = $client->{request};
  my $end = index($request, "\r\n\r\n");
  if ($end < 0) {
   $reject->($client, $REASONS{BadRequest}) if length($request) > 8192;
   return;
  }
  if ($end > 8192) { $reject->($client, $REASONS{BadRequest}); return; }
  $client->{tail} = substr($request, $end + 4, $MAX_PAYLOAD);
  my $line = substr($request, 0, $end); $line =~ s/\r\n.*\z//s;
  my @words = split(/[ \t]+/, $line); my $target = @words >= 2 ? $words[1] : "";
  unless (@words && $words[0] eq "CONNECT") {
   my $reason = $target =~ /\Ahttp:\/\//i ? $REASONS{PlainHttp} : $REASONS{BadRequest};
   $reject->($client, $reason); return;
  }
  if (@words != 3) { $reject->($client, $REASONS{BadRequest}); return; }
  my $colon = rindex($target, ":");
  my ($host, $port_text) = $colon < 0 ? ("", "") :
   (substr($target, 0, $colon), substr($target, $colon + 1));
  $host = substr($host, 1, -1) if $host =~ /\A\[.*\]\z/;
  my $valid = length($host) >= 1 && length($host) <= 253 &&
   $host !~ /[^\x21-\x7e]/ && $port_text =~ /\A[0-9]+\z/;
  if (!$valid || $port_text > 65535) { $reject->($client, $REASONS{BadRequest}); return; }
  if ($next > 2147483647) { $reject->($client, $REASONS{StreamLimit}); return; }
  $client->{id} = $next++; $streams{$client->{id}} = $client; $client->{phase} = "opening";
  $enqueue_frame->(2, $client->{id}, pack("nC", $port_text, length($host)) . $host);
 };
 my $host_hello = sub {
  my ($type, $stream, $payload) = @_;
  my $expected = pack("a4CCCCnN", "PWRP", 1, 1, 0, 0, $port, 0);
  invalid() unless $type == 1 && $stream == 0 && $payload eq $expected;
  $ready = 1;
 };
 my $host_frame = sub {
  my ($type, $stream, $payload) = @_; my $size = length($payload);
  unless ($ready) { $host_hello->($type, $stream, $payload); return; }
  invalid() unless $type == 3 || $type == 4 || $type == 5 ||
                   $type == 6 || $type == 7 || $type == 9;
  invalid() unless ($type == 9) == ($stream == 0);
  if ($type == 9) {
   invalid() unless $size == 1 && unpack("C", $payload) <= 19;
   return 0;
  }
  my $client = $streams{$stream}; unless ($client) { return if $stream < $next; invalid(); }
  if ($type == 3) {
   my $reason = $size == 1 ? unpack("C", $payload) : -1;
   invalid() unless $reason >= 0 && $reason <= 19 && $client->{phase} eq "opening";
   if ($reason == $REASONS{Ok}) {
    $client->{phase} = "relay";
    $queue_client->($client, "HTTP/1.1 200 Connection Established\r\n\r\n", 0, 0);
    if (length($client->{tail})) {
     $enqueue_frame->(4, $stream, $client->{tail});
     $client->{window} -= length($client->{tail}); $client->{tail} = "";
    }
   } else {
    delete $streams{$stream}; $client->{id} = undef;
    $queue_client->($client, response($reason), 0, 1);
   }
  } elsif ($type == 4) {
   invalid() unless $size >= 1 && $size <= $MAX_PAYLOAD && $client->{phase} eq "relay"
                    && $size <= $client->{receive};
   push @{$client->{output}}, [$payload, 1]; $client->{receive} -= $size;
  } elsif ($type == 5) {
   invalid() unless $size == 4; my $amount = unpack("N", $payload);
   invalid() unless $amount >= 1 && $amount <= 1073741824 &&
                    $client->{window} + $amount <= 2147483647;
   $client->{window} += $amount;
  } elsif ($type == 6) {
   invalid() unless $size == 0 && !$client->{host_close};
   $client->{host_close} = 1; $client->{drain_at} = time + $DRAIN_SECONDS if $client->{client_close} && @{$client->{output}};
   if (!@{$client->{output}}) { my $ok = shutdown($client->{socket}, 1); $drop->($client, $ok || $client->{client_close} ? 0 : 1) if !$ok || $client->{client_close}; }
  } elsif ($type == 7) {
   invalid() unless $size == 1 && unpack("C", $payload) <= 19;
   $drop->($client);
  }
  return;
 };
 my $frames = sub {
  while (length($input) >= 8) {
   my ($type, $flags, $size, $stream) = unpack("CCnN", substr($input, 0, 8));
   invalid() if $flags || $size > $MAX_PAYLOAD || ($stream & 0x80000000);
   return unless length($input) >= 8 + $size;
   my $payload = substr($input, 8, $size); substr($input, 0, 8 + $size, "");
   my $status = $host_frame->($type, $stream, $payload); return $status if defined $status;
  }
  return;
 };
 my $read_host = sub {
  my $size = sysread(STDIN, my $data, $MAX_PAYLOAD); die unless defined $size;
  return 0 if $size == 0; $input .= $data; return $frames->();
 };
 my $read_client = sub {
  my ($client) = @_; my $limit = $client->{phase} eq "head" ? $MAX_PAYLOAD :
   $client->{window} < $MAX_PAYLOAD ? $client->{window} : $MAX_PAYLOAD;
  my $size = sysread($client->{socket}, my $data, $limit);
  unless (defined $size) { return if $!{EAGAIN}; $drop->($client, 1); return; }
  unless ($size) {
   $client->{client_close} = 1;
   if (defined $client->{id} && !$client->{close_sent}) {
    $enqueue_frame->(6, $client->{id}); $client->{close_sent} = 1; $client->{drain_at} = time + $DRAIN_SECONDS if $client->{host_close} && @{$client->{output}}; $drop->($client) if $client->{host_close} && !@{$client->{output}};
   } elsif ($client->{phase} eq "head") { $drop->($client); }
   return;
  }
  if ($client->{phase} eq "head") {
   $client->{request} .= $data; $parse_request->($client);
  } elsif ($client->{phase} eq "relay") {
   $enqueue_frame->(4, $client->{id}, $data); $client->{window} -= $size;
  }
 };
 my $write_client = sub {
  my ($client) = @_; my $current = $client->{output}[0];
  my $size = syswrite($client->{socket}, $current->[0], length($current->[0]));
   unless (defined $size) { $drop->($client, $client->{client_close} && $client->{host_close} ? 0 : 1); return; }
  substr($current->[0], 0, $size, "");
  if ($current->[1] && defined $client->{id}) {
   $client->{receive} += $size;
   $enqueue_frame->(5, $client->{id}, pack("N", $size));
  }
  shift @{$client->{output}} unless length($current->[0]);
  unless (@{$client->{output}}) {
   if ($client->{close_after}) { $drop->($client); }
   elsif ($client->{host_close}) { my $ok = shutdown($client->{socket}, 1); $drop->($client, $ok || $client->{client_close} ? 0 : 1) if !$ok || $client->{client_close}; }
  }
 };
 while (1) { my @client_snapshot = @clients;
  for my $client (@client_snapshot) {
   next unless grep { $_ == $client } @clients;
   if ($client->{drain_at} && $client->{drain_at} <= time) { $drop->($client); next; }
   $reject->($client, $REASONS{BadRequest})
    if $client->{phase} eq "head" && time - $client->{started} >= 10;
  }
  my $read = IO::Select->new(\*STDIN); $read->add($listener) if $ready; my @watch_clients = @clients;
  for my $client (@watch_clients) { $read->add($client->{socket}) if !$client->{client_close} &&
   ($client->{phase} eq "head" || $client->{phase} eq "relay" && $client->{window} > 0); }
  my @readable = $read->can_read(0.25);
  my $write = IO::Select->new();
  $write->add(\*STDOUT) if length($output);
  for my $client (@watch_clients) { $write->add($client->{socket}) if @{$client->{output}}; }
  my @writable = $write->can_write(0);
  my (%read_fd, %write_fd);
  $read_fd{fileno($_)} = 1 for @readable; $write_fd{fileno($_)} = 1 for @writable;
  if ($read_fd{0}) { my $status = $read_host->(); return $status if defined $status; }
  if ($write_fd{1}) {
   my $size = syswrite(STDOUT, $output, length($output)); die unless defined $size;
   substr($output, 0, $size, "");
  }
  my @read_clients = grep { $read_fd{fileno($_->{socket})} } @clients;
  for my $client (@read_clients) { next unless grep { $_ == $client } @clients; $read_client->($client); }
  my @write_clients = grep { $write_fd{fileno($_->{socket})} } @clients;
  for my $client (@write_clients) { next unless grep { $_ == $client } @clients; $write_client->($client); }
  $accept->() if $ready && $read_fd{fileno($listener)};
 }
}
my $status = eval { main() };
if ($@) { exit 3 if ref($@) eq "InvalidHostFrame"; exit 4; }
close(STDIN); close(STDOUT);
exit 0 if $status == 0;
exit $status;
