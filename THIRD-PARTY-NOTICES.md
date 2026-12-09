# Componentes de terceiros / Third-party components

## wireproxy (aba Rotas / Routes tab)

O HiddenApp embute o executável do **wireproxy**, compilado sem alterações a partir do código oficial
(https://github.com/whyvl/wireproxy, versão em `tools/wireproxy.version`) pelo script `tools/build-wireproxy.ps1`
no workflow de publicação. Ele conecta em um servidor WireGuard e abre um proxy SOCKS5 local, sem driver.

HiddenApp bundles the **wireproxy** executable, built unmodified from the official source by the release workflow.

Licença / License: ISC

```
Copyright (c) 2026 Tsz Fung Wong <im@windtfw.com>

Permission to use, copy, modify, and distribute this software for any
purpose with or without fee is hereby granted, provided that the above
copyright notice and this permission notice appear in all copies.

THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.
```

"WireGuard" é marca registrada de Jason A. Donenfeld. / "WireGuard" is a registered trademark of Jason A. Donenfeld.

## QRCoder

Gera o QR code do Pix. Licença MIT — https://github.com/codebude/QRCoder
