namespace PS2Kit.Core.Zso;

/// <summary>
/// LZ4 de bloco (sem moldura), escrito a partir das regras públicas do formato.
/// O codificador obedece às regras de fim de bloco; o decodificador é estrito
/// (rejeita tudo que um bloco válido gerado por nós não faria).
/// </summary>
public static class Lz4Block
{
    private const int MinMatch = 4;
    private const int LastLiterals = 5;       // os últimos 5 bytes são sempre literais
    private const int MatchFindLimit = 12;    // o último match começa pelo menos 12 bytes antes do fim
    private const int MaxOffset = 65535;
    private const int HashBits = 12;

    /// <summary>
    /// Comprime <paramref name="source"/> como um bloco LZ4 cru. Devolve o tamanho gravado em
    /// <paramref name="destination"/>, ou 0 se não coube ou se a entrada tem menos de 13 bytes.
    /// </summary>
    public static int Compress(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        int n = source.Length;
        if (n < MatchFindLimit + 1) return 0;

        Span<int> table = stackalloc int[1 << HashBits];
        table.Fill(-1);

        int op = 0;
        int anchor = 0;
        int i = 0;
        int lastMatchStart = n - MatchFindLimit;
        int matchEndLimit = n - LastLiterals;

        while (i <= lastMatchStart)
        {
            uint seq = Read32(source, i);
            int h = (int)((seq * 2654435761u) >> (32 - HashBits));
            int cand = table[h];
            table[h] = i;

            if (cand >= 0 && i - cand <= MaxOffset && Read32(source, cand) == seq)
            {
                int len = MinMatch;
                while (i + len < matchEndLimit && source[cand + len] == source[i + len]) len++;

                if (!WriteSequence(destination, ref op, source.Slice(anchor, i - anchor), i - cand, len))
                    return 0;
                i += len;
                anchor = i;
            }
            else
            {
                i++;
            }
        }

        return WriteLastLiterals(destination, ref op, source[anchor..]) ? op : 0;
    }

    /// <summary>
    /// Descomprime estritamente. <c>true</c> só se produziu exatamente <c>destination.Length</c> bytes
    /// respeitando todas as regras de fim de bloco. <paramref name="consumed"/> é quanto de
    /// <paramref name="source"/> foi usado; o que sobrar é preenchimento.
    /// </summary>
    public static bool TryDecompress(ReadOnlySpan<byte> source, Span<byte> destination, out int consumed)
    {
        consumed = 0;
        int ip = 0, op = 0;
        int outLen = destination.Length;

        while (true)
        {
            if (ip >= source.Length) return false;
            int token = source[ip++];

            int litLen = token >> 4;
            if (litLen == 15 && !ReadExtra(source, ref ip, ref litLen)) return false;
            if (litLen > source.Length - ip || litLen > outLen - op) return false;
            source.Slice(ip, litLen).CopyTo(destination[op..]);
            ip += litLen;
            op += litLen;

            if (op == outLen)
            {
                // Última sequência: só literais, sem offset, nibble baixo do match zerado.
                if ((token & 0x0F) != 0) return false;
                consumed = ip;
                return true;
            }

            if (source.Length - ip < 2) return false;
            int offset = source[ip] | (source[ip + 1] << 8);
            ip += 2;
            if (offset == 0 || offset > op) return false;

            int matchLen = token & 0x0F;
            if (matchLen == 15 && !ReadExtra(source, ref ip, ref matchLen)) return false;
            matchLen += MinMatch;

            // Match começa a ≥ 12 bytes do fim e termina antes dos últimos 5 bytes.
            if (op > outLen - MatchFindLimit) return false;
            if (matchLen > outLen - LastLiterals - op) return false;

            int from = op - offset;
            for (int k = 0; k < matchLen; k++) destination[op + k] = destination[from + k]; // cópia byte a byte: o match pode se sobrepor
            op += matchLen;
        }
    }

    private static bool ReadExtra(ReadOnlySpan<byte> src, ref int ip, ref int value)
    {
        while (true)
        {
            if (ip >= src.Length) return false;
            int b = src[ip++];
            value += b;
            if (value > int.MaxValue / 2) return false;
            if (b != 255) return true;
        }
    }

    private static uint Read32(ReadOnlySpan<byte> s, int i) =>
        s[i] | ((uint)s[i + 1] << 8) | ((uint)s[i + 2] << 16) | ((uint)s[i + 3] << 24);

    private static int ExtraBytes(int v) => v < 15 ? 0 : (v - 15) / 255 + 1;

    private static void WriteExtra(Span<byte> dst, ref int op, int v)
    {
        if (v < 15) return;
        v -= 15;
        while (v >= 255) { dst[op++] = 255; v -= 255; }
        dst[op++] = (byte)v;
    }

    private static bool WriteSequence(Span<byte> dst, ref int op, ReadOnlySpan<byte> lits, int offset, int matchLen)
    {
        int l = lits.Length, m = matchLen - MinMatch;
        long need = 1L + ExtraBytes(l) + l + 2 + ExtraBytes(m);
        if (op + need > dst.Length) return false;

        dst[op++] = (byte)((Math.Min(l, 15) << 4) | Math.Min(m, 15));
        WriteExtra(dst, ref op, l);
        lits.CopyTo(dst[op..]);
        op += l;
        dst[op++] = (byte)(offset & 0xFF);
        dst[op++] = (byte)(offset >> 8);
        WriteExtra(dst, ref op, m);
        return true;
    }

    private static bool WriteLastLiterals(Span<byte> dst, ref int op, ReadOnlySpan<byte> lits)
    {
        int l = lits.Length;
        long need = 1L + ExtraBytes(l) + l;
        if (op + need > dst.Length) return false;

        dst[op++] = (byte)(Math.Min(l, 15) << 4);
        WriteExtra(dst, ref op, l);
        lits.CopyTo(dst[op..]);
        op += l;
        return true;
    }
}
