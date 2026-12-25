# Writes a package again with one change. The self-tests of the package scripts use it to make the
# broken packages those scripts must refuse.
#   perl change-package.pl <package> replace <file inside> <new content> [<new name>]
#   perl change-package.pl <package> add <name inside> <content>     after the files the package has
#   perl change-package.pl <package> remove <file inside>
# It needs perl with the modules perl brings for zip files.
use strict;
use warnings;
use IO::Uncompress::Unzip qw($UnzipError);
use IO::Compress::Zip qw($ZipError);

my ($package, $operation, $member, $content, $new_name) = @ARGV;
my ($out, $done);

sub slurp {
    my ($path) = @_;
    open(my $file, '<:raw', $path) or die "cannot read $path: $!\n";
    local $/;
    my $data = <$file>;
    close($file);
    return defined $data ? $data : '';
}

sub put {
    my ($name, $data) = @_;
    if ($out) { $out->newStream(Name => $name) or die "cannot write $name: $ZipError\n" }
    else { $out = IO::Compress::Zip->new("$package.new", Name => $name) or die "cannot write $package.new: $ZipError\n" }
    $out->print($data) if length $data;
}

my $in = IO::Uncompress::Unzip->new($package) or die "cannot read $package: $UnzipError\n";
my $status;
for ($status = 1; $status > 0; $status = $in->nextStream()) {
    my $name = $in->getHeaderInfo()->{Name};
    my ($data, $buffer) = ('');
    while (($status = $in->read($buffer)) > 0) { $data .= $buffer }
    last if $status < 0;
    if ($operation ne 'add' && $name eq $member) {
        $done++;
        next if $operation eq 'remove';
        $data = slurp($content);
        $name = $new_name if defined $new_name;
    }
    put($name, $data);
}
die "cannot read $package: $UnzipError\n" if $status < 0;
$in->close();
if ($operation eq 'add') {
    put($member, slurp($content));
    $done++;
}
$out->close();
die "$package has no $member\n" unless $done;
rename("$package.new", $package) or die "cannot replace $package: $!\n";
