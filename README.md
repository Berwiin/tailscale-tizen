<div align="center">

# Tailscale for older Samsung TVs

**Your home server on the TV, from anywhere.**
Tailscale for 2022 Samsung TVs with Tizen 6.5, running in the background while you watch.

<img src="docs/img/demo.gif" width="720" alt="Tailscale finds Jellyfin on the tailnet and shows the address for the Jellyfin app">

### [Download](https://github.com/Berwiin/tailscale-tizen/releases/latest) &nbsp;|&nbsp; [Česky](docs/NAVOD.md) &nbsp;|&nbsp; [Build it yourself](docs/BUILD.md) &nbsp;|&nbsp; [Support](https://ko-fi.com/martinfilip)

</div>

> [!NOTE]
> **It runs on a real TV.** Version 0.1.0 was installed on a Samsung QE43QN90B (Tizen 6.5) on 22 December 2026: it starts, logs in and joins the tailnet.
> **Version 0.1.1** adds the background service and the Jellyfin search. It passes the automatic tests, nobody has confirmed it on a TV yet.

> [!WARNING]
> Experimental software, use it at your own risk and without any warranty.
> Not affiliated with Tailscale, Samsung or Jellyfin.

The pictures here are drawn after the real screens of the app.

## What it does

| | |
|---|---|
| **Runs on Tizen 6.5** | The original app needs Tizen 8. This version is made for 2022 TVs with a 32-bit system |
| **Stays in the background** | Tailscale runs as a service of its own, made to keep going when you open another app |
| **Finds Jellyfin for you** | One button searches your tailnet, no typing of addresses with the remote |
| **Login with a QR code** | Point your phone at the TV and confirm |
| **Exit node** | Other devices on your tailnet can use the internet connection of the TV |
| **Starts again by itself** | If Tailscale crashes, the service starts it again |

## How it works

![The Jellyfin app connects to an address inside the TV, the Tailscale service carries it to your server](docs/img/how.png)

Apps on the TV cannot open `100.x` addresses of Tailscale directly. This app opens a local address for them, for example `http://127.0.0.1:8096`, and forwards it to your server through the encrypted network.

## How to get it

1. Switch on **Developer Mode** on the TV.
2. Download `Tailscale-tizen65-arm.tpk` from the **[latest release](https://github.com/Berwiin/tailscale-tizen/releases/latest)**.
3. Install it with [Apps2Samsung](https://github.com/Apps2Samsung/Apps2Samsung), which also signs it for your TV.
4. Open **Tailscale** on the TV, choose **Log in** and scan the QR code.

| TV | |
|---|---|
| Samsung QE43QN90B, Tizen 6.5 | version 0.1.0 confirmed |
| Other 2022 models with Tizen 6.5 | should work, not tested |
| Tizen 8 and newer | use the [version by PatrickSt1991](https://github.com/PatrickSt1991/tailscale-tizen) |
| Tizen 6.0 and older | **no** |

## Jellyfin in three steps

1. In Tailscale open **App routing (forwards)**.
2. Choose **Find Jellyfin on my tailnet**. It looks on port 8096 and on 30013, which TrueNAS uses.
3. Type the address it shows into the Jellyfin app on the TV, usually `http://127.0.0.1:8096`.

## Good to know

| | |
|---|---|
| **After unplugging the TV** | Open Tailscale once. Automatic start needs a partner certificate from Samsung |
| **"Signed with a different certificate"** | An older copy is still on the TV. Remove it, or switch on *Override existing app* in Apps2Samsung |
| **The icon disappears** | Seen on the test TV, cause not known yet. Check in Apps2Samsung whether the app is still installed |
| **The whole TV through the VPN** | Not possible, Samsung does not allow it. Only the addresses you forward go through Tailscale |
| **Something does not work** | Open `http://TV_ADDRESS:8081` on your home network. The log is there, with login links hidden |

## Support the project

<p align="center"><a href="https://ko-fi.com/martinfilip"><img src="docs/img/kofi.svg" width="760" title="Click or scan the QR code" alt="This project runs on coffee. Support it on Ko-fi, ko-fi.com/martinfilip"></a></p>

Click the picture or scan the QR code with your phone.

Did it bring your films to the TV? A coffee pays for the next evening of work on this version for older TVs.

<details>
<summary><b>For developers</b></summary>

```sh
make build PROJECT=Tailscale65    # Tizen 6.5, needs the .NET Core 3.1 SDK and Go
make build                        # Tizen 8
```

| Where | What |
|---|---|
| `Tailscale/` | shared code: screens, engine, forwards, Jellyfin search |
| `Tailscale65/` | Tizen 6.5: background service, connection to tailscaled, small JSON reader |
| `Tailscale65.Smoke/` | tests on .NET Core 3.1 against a real ARM `tailscaled` |

**Tested before every release:** start and restart of tailscaled, reading its state, changing settings, searching for a server, data through a forward, the QR code. The screens and the service itself can only be tested on a TV.

Certificates, manual signing and the rest are in [docs/BUILD.md](docs/BUILD.md).

</details>

## Thanks and licence

Built on [tailscale/tailscale-tizen](https://github.com/tailscale/tailscale-tizen) by Tailscale and on the [version by PatrickSt1991](https://github.com/PatrickSt1991/tailscale-tizen), who added the forwards for apps. Licence: BSD 3-Clause, see [LICENSE](LICENSE). Font in the pictures: Saira, SIL Open Font License. Tailscale, Samsung and Jellyfin are trademarks of their owners. Ko-fi supports the author of this version, not Tailscale.

---

<div align="center">

### ⭐ [A star on GitHub helps too](https://github.com/Berwiin/tailscale-tizen)

It costs nothing and helps other owners of older TVs find this project. Thank you!

</div>
