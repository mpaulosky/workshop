#!/usr/bin/env perl
# Prints each run of a factory/bin script, in the files it's given, that doesn't pass --no-launch-profile, as
# "<file>: dotnet ... <script>". tests/apply.test.sh runs it: dotnet run gives a script the environment variables of a
# launch profile beside it, which a sandboxed command can write.
#
# It reads the words after each "dotnet", across lines, skipping the markers a wrapped command carries (\, //, #, *):
# - A factory/bin script is any .cs word under factory/bin/, its file name a $var included.
# - "dotnet <factory/bin script>" is a run, which can't take the flag.
# - After "dotnet run", the first factory/bin script is the one run. A $var or ${var} is, when no such script
#   follows it before the command ends, as checks.sh runs summary.cs.
# - The command ends at --, at a closing ` or ), at a shell operator, at the next dotnet, or after 40 words. Another
#   .cs or .csproj means it runs something else.
use strict;
use warnings;

local $/;
for my $file (@ARGV) {
	open my $in, '<', $file or die "$file: $!";
	my $text = <$in>;
	close $in;
	while ($text =~ /\bdotnet\b/g) {
		my @words = grep { length } split /\s+/, substr($text, pos($text), 2000);
		my ($run, $flag, $script, $variable, @shown) = (0, 0);
		for my $i (0 .. $#words) {
			last if $i >= 40;
			my $raw = $words[$i];
			if ($raw =~ m{^(?:\\|/{2,}|#+|\*)$}) {
				push @shown, $raw;
				next;
			}
			last if $i > 0 && $raw =~ /^`/;
			(my $word = $raw) =~ s/^[`"'(*\[]+|[`"'),.;:*}\]\\]+$//g;
			$word .= '}' if $word =~ /^\$\{\w+$/;
			my $ends = $raw =~ /[`)][`"'),.;:*}\]\\]*$/;
			last if $word eq 'dotnet' || $word =~ /^(?:--|;|\||\|\||&&|then|do|fi|done)$/;
			if ($word =~ m{factory/bin/\S+\.cs$}) {
				($script, $variable) = ($word, undef);
				push @shown, $word;
				last;
			}
			if (!$run) {
				last if $word ne 'run';
				$run = 1;
				push @shown, $word;
				last if $ends;
				next;
			}
			if ($word =~ /\.cs(?:proj)?$/) {
				($script, $variable) = (undef, undef);
				last;
			}
			$flag = 1 if $word eq '--no-launch-profile';
			push @shown, $word;
			$variable = [@shown] if $word =~ /^\$\{?\w+\}?$/;
			last if $ends;
		}
		@shown = @$variable if !defined $script && $variable;
		next unless defined $script || $variable;
		next if $run && $flag;
		print "$file: ", join(' ', 'dotnet', @shown), "\n";
	}
}
