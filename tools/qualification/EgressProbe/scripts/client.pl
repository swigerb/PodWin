use strict;
use warnings;
use IO::Socket::INET;

exit 3 unless @ARGV == 2;
my ($port, $total) = @ARGV;

sub socket_write_all {
    my ($socket, $data) = @_;
    while (length $data) {
        my $count = syswrite($socket, $data);
        exit 6 unless defined $count;
        substr($data, 0, $count, "");
    }
}

my $socket = IO::Socket::INET->new(
    PeerAddr => "127.0.0.1", PeerPort => $port, Proto => "tcp", Timeout => 15
);
exit 4 unless $socket;
$socket->autoflush(1);
print $socket "CONNECT example.test:443 HTTP/1.1\r\nHost: example.test:443\r\n\r\n";
my $head = "";
while (index($head, "\r\n\r\n") < 0 && length($head) < 8192) {
    my $count = sysread($socket, $head, 8192 - length($head), length($head));
    exit 5 unless defined($count) && $count > 0;
}
exit 5 unless $head =~ /^HTTP\/1\.1 200 /;
my $remaining = $total;
my $block = pack("C*", 0 .. 255) x 64;
my $same = 1;
while ($remaining) {
    my $chunk = substr($block, 0, $remaining < length($block) ? $remaining : length($block));
    socket_write_all($socket, $chunk);
    my $received = 0;
    while ($received < length($chunk)) {
        my $reply = "";
        my $count = sysread($socket, $reply, length($chunk) - $received);
        exit 6 unless defined($count) && $count > 0;
        $same = 0 unless $reply eq substr($chunk, $received, $count);
        $received += $count;
    }
    $remaining -= length($chunk);
}
shutdown($socket, 1);
print "{\"bytes\":$total,\"identical\":" . ($same ? "true" : "false") . "}\n";
