# EgressProbe Phase Q prototype relay. Minimal PWRP/1 only.
use strict;
use warnings;
use IO::Socket::INET;
use IO::Select;
use POSIX;
use Socket qw(SHUT_WR);
use Fcntl;

sub frame {
    my ($type, $stream, $payload) = @_;
    return pack("CCn", $type, 0, length($payload)) . pack("N", $stream) . $payload;
}

sub write_all {
    my ($data) = @_;
    while (length $data) {
        my $count = syswrite(STDOUT, $data);
        die unless defined $count;
        substr($data, 0, $count, "");
    }
}

sub read_exact {
    my ($length) = @_;
    my $data = "";
    while (length($data) < $length) {
        my $count = sysread(STDIN, $data, $length - length($data), length($data));
        die unless defined($count) && $count > 0;
    }
    return $data;
}

sub socket_write_all {
    my ($socket, $data) = @_;
    while (length $data) {
        my $count = syswrite($socket, $data);
        die unless defined $count;
        substr($data, 0, $count, "");
    }
}

sub read_frame {
    my $header = read_exact(8);
    my ($type, $flags, $length, $stream) = unpack("CCnN", $header);
    die if $flags || $length > 16384 || $stream >= 0x80000000;
    return ($type, $stream, read_exact($length));
}

eval {
    exit 3 unless @ARGV == 2 && $ARGV[0] eq "pwrp1";
    my $port = $ARGV[1];
    exit 3 unless $port =~ /^\d+$/ && $port >= 1024 && $port <= 65535;
    my $listener = IO::Socket::INET->new(
        LocalAddr => "127.0.0.1", LocalPort => $port, Proto => "tcp",
        Listen => 64, ReuseAddr => 0
    );
    exit 2 unless $listener;
    binmode STDIN;
    binmode STDOUT;
    STDOUT->autoflush(1);
    write_all(frame(1, 0, "PWRP" . pack("CCCCn", 1, 2, 2, 0, $port)));
    my ($hello_type, $hello_stream, $hello) = read_frame();
    die unless $hello_type == 1 && $hello_stream == 0 &&
        $hello eq "PWRP" . pack("CCCCn", 1, 1, 0, 0, $port);

    my $selector = IO::Select->new($listener, \*STDIN);
    my ($client, $stream, $opened, $send_window, $close_sent) = (undef, 0, 0, 131072, 0);
    while (1) {
        for my $ready ($selector->can_read(1)) {
            if ($ready == $listener) {
                $client = $listener->accept();
                next unless $client;
                $client->autoflush(1);
                my $head = "";
                while (index($head, "\r\n\r\n") < 0 && length($head) < 8192) {
                    my $count = sysread($client, $head, 8192 - length($head), length($head));
                    last unless defined($count) && $count > 0;
                }
                my ($request, $tail) = split(/\r\n\r\n/, $head, 2);
                my ($line) = split(/\r\n/, $request, 2);
                my ($method, $authority) = split(/ /, $line, 3);
                unless (defined($authority) && $method eq "CONNECT" && $authority =~ /^(.*):(\d+)$/) {
                    $client->close();
                    $client = undef;
                    next;
                }
                my ($host, $port_value) = ($1, $2);
                $host =~ s/^\[|\]$//g;
                unless ($port_value >= 1 && $port_value <= 65535 &&
                    length($host) >= 1 && length($host) <= 253 && $host =~ /^[\x21-\x7e]+$/) {
                    $client->close();
                    $client = undef;
                    next;
                }
                $stream++;
                write_all(frame(2, $stream, pack("nC", $port_value, length($host)) . $host));
                $selector->add($client);
                if (length($tail // "")) {
                    die "unexpected client tail";
                }
                next;
            }
            if (defined($client) && $ready == $client) {
                my $wanted = $send_window > 16384 ? 16384 : $send_window;
                my $data = "";
                my $count = $wanted ? sysread($client, $data, $wanted) : 0;
                if (!$count) {
                    write_all(frame(6, $stream, "")) unless $close_sent++;
                    $selector->remove($client);
                    $client->close();
                    $client = undef;
                    next;
                }
                next unless $opened;
                write_all(frame(4, $stream, $data));
                $send_window -= $count;
                next;
            }
            my ($type, $incoming, $payload) = read_frame();
            die unless !$incoming || $incoming == $stream;
            if ($type == 3 && $incoming == $stream && length($payload) == 1) {
                if (unpack("C", $payload) == 0 && $client) {
                    $opened = 1;
                    socket_write_all($client, "HTTP/1.1 200 Connection Established\r\n\r\n");
                } else {
                    $client->close() if $client;
                    $client = undef;
                }
            } elsif ($type == 4 && $incoming == $stream && length($payload) > 0 && $client) {
                socket_write_all($client, $payload);
                write_all(frame(5, $stream, pack("N", length($payload))));
            } elsif ($type == 5 && $incoming == $stream && length($payload) == 4) {
                my $increment = unpack("N", $payload);
                die if !$increment || $increment > 1073741824;
                $send_window += $increment;
            } elsif ($type == 6 && $incoming == $stream && length($payload) == 0) {
                shutdown($client, SHUT_WR) if $client;
            } else {
                die;
            }
        }
    }
};
exit 3 if $@;
