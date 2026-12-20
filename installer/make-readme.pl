# Writes README.md from the text inside Guide.cs, so the F5 guide and the README never differ.
local $/; open F,'<:raw','Guide.cs'; my $g=<F>; close F; $g=~s/\r\n/\n/g;
my %c; while($g=~/(\w+) = "([^"]+)"/g){$c{$1}=$2}
my $o="# Hustle by Ear 3.0.0\n\nA screen reader mod for the game Scam With Your Friends, by demon of fire. It speaks through NVDA. Neither the mod nor its installer goes online.\n\nInstall: close the game, run `Hustle by Ear.exe`, answer Yes, then start the game from Steam with NVDA running.\n\nInside the game, F5 opens this same guide and F1 speaks the keys for the place you are in.\n";
while($g=~/new Section \{ Title = ("([^"]+)"|\w+), Lines = new\[\]\n\s+\{\n(.*?)\n            \} \}/sg){ my($t,$b)=($2//$c{$1},$3); $o.="\n## $t\n\n"; while($b=~/^\s+"(.*)",$/mg){$o.="- $1\n"} }
$o.="\n## Credits\n\nThe installer includes BepInEx (https://github.com/BepInEx/BepInEx) and the NVDA controller client (https://github.com/nvaccess/nvda).\n";
open F,'>:raw','README.md'; print F $o; close F;
