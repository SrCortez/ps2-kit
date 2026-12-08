# Dados de teste dos apps

`langs-sample.7z` foi feito por nós, só com texto falso (nada de terceiro). Estrutura: uma pasta
`OPNPS2LD-LANGS\` com `langs-teste.zip`, que tem `Portuguese_BR-vTESTE\lang_Portuguese_BR.lng`,
`Portuguese_BR-vTESTE\font_Portuguese_BR.ttf` e `French-vTESTE\lang_French.lng`.

Como foi feito (7-Zip, LZMA2):

```
Compress-Archive -Path Portuguese_BR-vTESTE,French-vTESTE -DestinationPath OPNPS2LD-LANGS\langs-teste.zip
7z a -t7z -m0=lzma2 langs-sample.7z OPNPS2LD-LANGS
```
