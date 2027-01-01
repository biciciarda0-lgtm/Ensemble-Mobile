"""Install diagnostic hooks in a pristine Godot 4.8 Gradle project."""
from pathlib import Path
import shutil
root = Path('android/build')
app = root / 'dataLib/src/main/java/com/godot/game/GodotApp.java'
text = app.read_text()
assert text.count('public void onCreate(Bundle savedInstanceState) {') == 1
text = text.replace('public void onCreate(Bundle savedInstanceState) {', 'public void onCreate(Bundle savedInstanceState) {\n\t\tBootTrace.begin(this);')
text = text.replace('super.onCreate(savedInstanceState);', 'super.onCreate(savedInstanceState);\n\t\tBootTrace.mark(this, "activity super.onCreate done");')
text = text.replace('super.onGodotMainLoopStarted();', 'BootTrace.mark(this, "Godot main loop started");\n\t\tsuper.onGodotMainLoopStarted();')
text = text.replace('super.onResume();', 'super.onResume();\n\t\tBootTrace.mark(this, "activity resumed");')
app.write_text(text)
shutil.copyfile('.github/scripts/AndroidBootTrace.java', app.parent / 'BootTrace.java')
shutil.copyfile('.github/scripts/FramePolicy.java', app.parent / 'FramePolicy.java')

# Godot Gradle template, main application only.
import re
manifest = root / 'AndroidManifest.xml'
if not manifest.exists():
    manifest = root / 'src/main/AndroidManifest.xml'
body = manifest.read_text()
def game_tag(m):
    tag = re.sub(r'\s+android:(appCategory|isGame)="[^"]*"', '', m.group())
    return tag.replace('<application', '<application android:appCategory="game" android:isGame="true"',1)
body,n = re.subn(r'<application\b[^>]*>',game_tag,body,count=1)
assert n == 1
manifest.write_text(body)
