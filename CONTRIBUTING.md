# Como contribuir

Obrigado pelo interesse. O PS2 Kit é um programa para Windows (C# / .NET 10 + WPF) que prepara pendrive, cartão e HD
externo USB para o PS2 e o PS3.

## Antes de escrever código

- **Erro ou ideia:** abra uma issue pelos modelos do repositório. Falha de segurança: veja o [SECURITY.md](SECURITY.md).
- **Mudança grande:** abra uma issue antes, para combinar o caminho.

## Regras que não se negociam

1. **Nunca formatar nem gravar em disco que não seja USB ou cartão**, nem no disco do Windows. A única exceção é a pasta
   de jogos que a pessoa escolhe nas Configurações: ali o programa só renomeia `.iso` e cria `.iso` a partir de `.zso`,
   sem sobrescrever e com desfazer.
2. **Nenhum teste automático toca disco físico.** Teste de formatação, só em VHD (`scripts/testar-formatacao-vhd.ps1`,
   como administrador). Os testes comuns usam pasta temporária e dublês; nada de rede e nada de `Thread.Sleep` como prova.
3. **Nada de terceiro embutido:** OPL, wLaunchELF, Cheat Device, artes, base de nomes, BIOS e jogos nunca entram no
   repositório nem no pacote. O que o programa precisa é baixado da fonte registrada, na hora, e conferido.
4. **Biblioteca nova** só com motivo forte e licença compatível com a GPL versão 3. Diga na issue qual é e por quê.
5. **ISO de PS2 se lê pela ISO9660**, nunca pela UDF.
6. **Textos na tela em português do Brasil, sem jargão, e todo erro diz o que fazer.** Texto cru de exceção nunca vai
   para a tela (há teste que reprova). As regras da interface estão em [docs/interface.md](docs/interface.md).
7. **Nenhum caminho fixo de máquina no código.**

## Como compilar e testar

```
dotnet build
dotnet test
```

A compilação não pode ter avisos e a suíte inteira tem de passar. Correção de defeito vem com um teste que falhava
antes dela.

## Licença das contribuições

O PS2 Kit é distribuído sob a [GNU GPL versão 3](LICENSE). Ao mandar uma contribuição, você concorda que ela seja
distribuída sob a mesma licença.
