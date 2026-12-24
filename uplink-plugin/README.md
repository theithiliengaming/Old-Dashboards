# The Dashes plugin for Interstellar Uplink

Uplink's plugins are compiled into the app for now; it can't load one from a separate file yet. So the plugin is the dash library plus a small change to Uplink:

- `uplink.patch`: the hooks in Uplink. Dashes shows under Plugins, off until switched on, and its panel works on the game, in the app, in a window or on a custom tab.
- `files/`: the new files that go with it.
- `add-to-uplink.sh`: puts all of it into a copy of Co-Driver-App.

```
git clone https://github.com/theithiliengaming/Co-Driver-App uplink
git -C uplink checkout 7f148a8
bash uplink-plugin/add-to-uplink.sh uplink
dotnet publish uplink/src/Uplink.Panel/Uplink.Panel.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o release/Uplink-with-Dashes
```

The build uses Co-Driver v1.5.4 (`7f148a8`). The copy it makes doesn't offer Uplink's normal updates, because they would take the plugin out. For a newer Uplink, change `UPLINK_REF` and `UPLINK_VERSION` in `.github/workflows/build.yml`.

 To make it part of Uplink for good, run the script on a branch of Co-Driver-App and open a pull request.

No event needs this plugin. Its panel counts as a telemetry panel, so an event that switches telemetry panels off switches it off too.
