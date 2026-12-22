# NHL 27 Live Editor

An unofficial live editor for NHL 27, for the Faceoff PC emulator. Version **0.1 Beta**.

It changes players, coaches, scouts and your Be a Pro career **while the game is running**. Press **F9** in the game to show or hide it.

## What it does

**Players**
- Ratings, overall, potential, growth, player type and tendencies
- X-Factors, position, second position and hand
- Contract years, clauses and extensions
- Heal injuries

**Franchise**
- **Coaches:** grades and overall for your own team's staff
- **Scouts:** abilities, home region and type
- **Line Chemistry:** lock your team's lines at anything from -6 to +6
- **Trade:** move players and draft picks between any two teams
- **Scouting:** fully scout pro players or the upcoming draft class

**Be a Pro**
- Energy (up to 12, the game's limit), health, X-Factor points, trait points and money
- Likeability with your brand, management and teammates
- Line scores: even strength, power play, penalty kill, extra attacker and shootout
- Switches that keep energy, health and likeability from dropping
- **Max everything** in one click (it leaves your money alone)

The editor sees which mode you're in and greys out the options for the other one.

## You need

- Your own copy of NHL 27 (PPSA34063), version **01.003.001**. Other versions are untested.
- The Faceoff emulator. Made with 0.60.1. This doesn't work on a real PS5.
- Windows 10 or 11, 64-bit. There's nothing else to install.

## Install

1. **Back up your saves:** copy `_SaveData\PPSA34063` from your Faceoff folder to somewhere safe.
2. Download `nhl27-live-editor-0.1.zip` from [Releases](https://github.com/Friskky1/nhl27-live-editor/releases) and extract it anywhere.
3. Start NHL 27 from the Faceoff launcher and load your franchise or Be a Pro career.
4. Run `NHL27LiveEditor.exe`. It finds the game by itself.

The editor only runs while NHL 27 is running. When you close the game, the editor closes too, about 5 seconds later.

The exe isn't signed, so Windows may show a "Windows protected your PC" message. If you're happy to run it, click **More info**, then **Run anyway**. The full source is here if you'd rather build it yourself.

To remove it, delete the folder. The editor changes no game files.

## How to use it

1. Go to a menu in the game, not in the middle of a match.
2. Press **F9** and make your changes.
3. Click **Apply to game** (or **Apply** in Be a Pro Options).
4. Leave the screen in the game and open it again to see the new numbers.
5. **Save in the game** to keep them.

**Undo last edit** puts the last change back.

## Good to know

- **Full scouting can become permanent.** If you turn it on and simulate a day, the game keeps the result. Save first.
- The line chemistry lock isn't stored in your save. It ends when the game closes.
- Coaches are limited to your own team's staff.
- If you gain or lose a player in a trade, set your lines again in the game.
- This is a beta that edits a running game, so a crash is possible. Keep backups.

## If something goes wrong

- **"Windows won't let the editor open it":** right-click the exe and choose **Run as administrator**.
- **"Start NHL 27 first":** the launcher alone isn't enough. Start the game, then open the editor.
- **The editor closed by itself:** the game closed or crashed. Start the game again, then the editor.
- **F9 does nothing:** it only works while the game or the editor is the window in front.
- **Career values are missing:** load your career, then press **Reload**.
- **Anything else:** `NHL27 Live Editor log.txt`, next to the exe, lists every change the editor made. Include it when you report a problem.

## Build it yourself

Run `build.cmd`. It uses the compiler that comes with Windows, so there's nothing to install. `test.cmd` runs the tests, and needs the game open in a franchise.

## Credits

A fan-made project, not affiliated with or endorsed by EA SPORTS, the NHL or the NHLPA. NHL 27 belongs to its owners. There are no game files here. Free to use, not for sale.
