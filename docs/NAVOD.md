<div align="center">

# Tailscale pro starší televize Samsung

**Tvůj domácí server na televizi, ať jsi kdekoli.**
Tailscale pro televize Samsung z roku 2022 se systémem Tizen 6.5. Běží na pozadí, zatímco se díváš.

<img src="img/demo.gif" width="720" alt="Tailscale najde Jellyfin a ukáže adresu pro aplikaci Jellyfin">

### [Stáhnout](https://github.com/Berwiin/tailscale-tizen/releases/latest) &nbsp;|&nbsp; [English](../README.md) &nbsp;|&nbsp; [Podpořit](https://ko-fi.com/martinfilip)

</div>

> [!NOTE]
> **Na skutečné televizi to běží.** Verze 0.1.0 byla 22. prosince 2026 nainstalovaná na Samsungu QE43QN90B (Tizen 6.5): spustí se, přihlásí a připojí do sítě.
> **Verze 0.1.1** přidává službu na pozadí a hledání Jellyfinu. Prošla automatickými testy, na televizi ji zatím nikdo nepotvrdil.

> [!WARNING]
> Experimentální software, používáš ho na vlastní riziko a bez záruky.
> Projekt nepatří firmám Tailscale, Samsung ani Jellyfin.

## Instalace

1. Zapni na televizi **vývojářský režim** (Developer Mode).
2. Stáhni `Tailscale-tizen65-arm.tpk` z **[posledního vydání](https://github.com/Berwiin/tailscale-tizen/releases/latest)**.
3. Nahraj ho přes [Apps2Samsung](https://github.com/Apps2Samsung/Apps2Samsung), které ho zároveň podepíše pro tvoji televizi.
4. Otevři na televizi **Tailscale**, zvol **Log in** a naskenuj QR kód.

## Jellyfin ve třech krocích

1. V Tailscale otevři **App routing (forwards)**.
2. Zvol **Find Jellyfin on my tailnet**. Hledá na portu 8096 a na portu 30013, který používá TrueNAS.
3. Adresu, kterou ukáže, zadej do Jellyfinu na televizi. Obvykle je to `http://127.0.0.1:8096`.

Adresy `100.x` aplikace na televizi přímo neotevřou, proto se jde přes místní adresu.

## Dobré vědět

| | |
|---|---|
| **Po vytažení ze zásuvky** | Otevři Tailscale jednou ručně. Automatický start vyžaduje partnerský certifikát Samsungu |
| **Hláška o jiném certifikátu** | Na televizi je ještě starší kopie. Odstraň ji, nebo v Apps2Samsung zapni *Override existing app* |
| **Zmizela ikona** | Stalo se na testovací televizi, příčina zatím není známá. Podívej se v Apps2Samsung, jestli je aplikace pořád nainstalovaná |
| **Celá televize přes VPN** | Nejde, Samsung to nedovolí. Přes Tailscale jdou jen přesměrované adresy |
| **Něco nefunguje** | Otevři v domácí síti `http://ADRESA_TELEVIZE:8081`. Je tam záznam, přihlašovací odkazy jsou skryté |

## Podpoř projekt

<p align="center"><a href="https://ko-fi.com/martinfilip"><img src="img/kofi-cs.svg" width="760" alt="Podpoř projekt na Ko-fi, ko-fi.com/martinfilip"></a></p>

Klikni na obrázek, nebo naskenuj QR kód telefonem.

Dostal ti tenhle projekt filmy na televizi? Káva zaplatí další večer práce na verzi pro starší televize.

---

<div align="center">

### ⭐ [Pomůže i hvězdička na GitHubu](https://github.com/Berwiin/tailscale-tizen)

Nic nestojí a díky ní projekt najdou další majitelé starších televizí. Děkuju!

</div>
