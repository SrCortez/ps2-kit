/* Programa minimo que roda a FatFs ORIGINAL (pasta fonte/) sobre um ARQUIVO novo e esparso, ou so na memoria,
   e imprime as estruturas gravadas. Nunca abre disco nem volume: so cria arquivo novo (CREATE_NEW), que some ao
   fechar (FILE_FLAG_DELETE_ON_CLOSE). Uso:
     fatfs_ref formatar <arquivo> <setores da particao> <setores ocultos> <bytes por cluster> <rotulo>
     fatfs_ref layout   -         <setores da particao> <setores ocultos> <bytes por cluster> <rotulo>           */
#include <windows.h>
#include <winioctl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "ff.h"
#include "diskio.h"

#define SS 512
#define MAX_MEM 16

PARTITION VolToPart[FF_VOLUMES] = { {0, 1} };	/* Logical drive 0 = partition 1 of the MBR we write ourselves */

static HANDLE g_file = INVALID_HANDLE_VALUE;	/* INVALID = memory mode */
static ULONGLONG g_total;						/* Sectors of the whole "drive" (hidden + partition) */
static DWORD g_hidden;
static DWORD g_last;							/* Highest sector written */
static int g_error;

/* Memory mode: only the non-zero sectors are kept; everything else reads as zero. */
static struct { DWORD lba; BYTE data[SS]; } g_mem[MAX_MEM];
static int g_nmem;

static int is_zero(const BYTE* p) { int i; for (i = 0; i < SS; i++) if (p[i]) return 0; return 1; }

static int mem_write(DWORD lba, const BYTE* p)
{
	int i;
	for (i = 0; i < g_nmem && g_mem[i].lba != lba; i++) ;
	if (i == g_nmem) {
		if (is_zero(p)) return 1;
		if (g_nmem == MAX_MEM) return 0;
		g_mem[g_nmem++].lba = lba;
	}
	memcpy(g_mem[i].data, p, SS);
	return 1;
}

static void mem_read(DWORD lba, BYTE* p)
{
	int i;
	memset(p, 0, SS);
	for (i = 0; i < g_nmem; i++) if (g_mem[i].lba == lba) memcpy(p, g_mem[i].data, SS);
}

static int seek_to(DWORD lba)
{
	LARGE_INTEGER pos;
	pos.QuadPart = (LONGLONG)lba * SS;
	return SetFilePointerEx(g_file, pos, NULL, FILE_BEGIN);
}

DSTATUS disk_initialize(BYTE pdrv) { return pdrv ? STA_NOINIT : 0; }
DSTATUS disk_status(BYTE pdrv) { return pdrv ? STA_NOINIT : 0; }

DRESULT disk_read(BYTE pdrv, BYTE* buff, LBA_t sector, UINT count)
{
	DWORD done;
	UINT i;
	if (pdrv || (ULONGLONG)sector + count > g_total) { g_error = 1; return RES_PARERR; }
	if (g_file == INVALID_HANDLE_VALUE) {
		for (i = 0; i < count; i++) mem_read(sector + i, buff + (size_t)i * SS);
		return RES_OK;
	}
	if (!seek_to(sector) || !ReadFile(g_file, buff, count * SS, &done, NULL) || done != count * SS) { g_error = 1; return RES_ERROR; }
	return RES_OK;
}

DRESULT disk_write(BYTE pdrv, const BYTE* buff, LBA_t sector, UINT count)
{
	DWORD done;
	UINT i;
	/* Only the MBR (sector 0) and the partition may be written. */
	if (pdrv || (sector < g_hidden && !(sector == 0 && count == 1)) || (ULONGLONG)sector + count > g_total) { g_error = 1; return RES_PARERR; }
	if (sector + count - 1 > g_last) g_last = sector + count - 1;
	if (g_file == INVALID_HANDLE_VALUE) {
		for (i = 0; i < count; i++) if (!mem_write(sector + i, buff + (size_t)i * SS)) { g_error = 1; return RES_ERROR; }
		return RES_OK;
	}
	if (!seek_to(sector) || !WriteFile(g_file, buff, count * SS, &done, NULL) || done != count * SS) { g_error = 1; return RES_ERROR; }
	return RES_OK;
}

DRESULT disk_ioctl(BYTE pdrv, BYTE cmd, void* buff)
{
	if (pdrv) return RES_PARERR;
	switch (cmd) {
	case CTRL_SYNC: return RES_OK;
	case GET_SECTOR_COUNT: *(LBA_t*)buff = (LBA_t)g_total; return RES_OK;
	case GET_BLOCK_SIZE: *(DWORD*)buff = 1; return RES_OK;
	}
	return RES_PARERR;
}

/* Fixed date (2026-01-01 00:00:00): the volume serial number is always the same for the same size. */
DWORD get_fattime(void) { return (DWORD)(2026 - 1980) << 25 | (DWORD)1 << 21 | (DWORD)1 << 16; }

static void put32(BYTE* p, DWORD v) { p[0] = (BYTE)v; p[1] = (BYTE)(v >> 8); p[2] = (BYTE)(v >> 16); p[3] = (BYTE)(v >> 24); }
static DWORD get32(const BYTE* p) { return p[0] | (DWORD)p[1] << 8 | (DWORD)p[2] << 16 | (DWORD)p[3] << 24; }

/* Non-zero 16-byte rows of every non-zero sector of the partition, with the sector number inside the partition. */
static int dump(void)
{
	static BYTE buf[2048 * SS];
	static const BYTE zero[16];
	DWORD lba = g_hidden, n, i;
	int row, k;

	while (lba <= g_last) {
		n = g_last - lba + 1;
		if (n > 2048) n = 2048;
		if (disk_read(0, buf, lba, n) != RES_OK) return 0;
		for (i = 0; i < n; i++) {
			BYTE* s = buf + (size_t)i * SS;
			if (is_zero(s)) continue;
			printf("setor %lu\n", lba + i - g_hidden);
			for (row = 0; row < SS; row += 16) {
				if (!memcmp(s + row, zero, 16)) continue;
				printf("%03X ", row);
				for (k = 0; k < 16; k++) printf("%02X", s[row + k]);
				printf("\n");
			}
		}
		lba += n;
	}
	return 1;
}

int main(int argc, char** argv)
{
	static FATFS fs;
	static BYTE work[1024 * SS];
	BYTE mbr[SS], vbr[SS], info[SS];
	MKFS_PARM opt;
	ULONGLONG sectors, hidden;
	DWORD cluster, ret;
	LARGE_INTEGER size;
	int to_file;
	FRESULT r;

	if (argc != 7 || (strcmp(argv[1], "formatar") && strcmp(argv[1], "layout"))) {
		fprintf(stderr, "uso: fatfs_ref formatar|layout <arquivo|-> <setores> <ocultos> <bytes por cluster> <rotulo>\n");
		return 2;
	}
	to_file = !strcmp(argv[1], "formatar");
	sectors = _strtoui64(argv[3], NULL, 10);
	hidden = _strtoui64(argv[4], NULL, 10);
	cluster = strtoul(argv[5], NULL, 10);
	if (!sectors || !hidden || cluster < SS || cluster > 128 * SS || (cluster & (cluster - 1)) ||
		sectors > 0xFFFFFFFF || hidden > 0xFFFFFFFF || sectors + hidden > 0xFFFFFFFF) {
		fprintf(stderr, "parametros fora da faixa\n");
		return 2;
	}
	g_hidden = (DWORD)hidden;
	g_total = sectors + hidden;

	if (to_file) {
		/* Device names are refused, and CREATE_NEW never opens something that already exists. */
		if (argv[2][0] == '\\' || argv[2][0] == '/') { fprintf(stderr, "so caminho comum de arquivo\n"); return 2; }
		g_file = CreateFileA(argv[2], GENERIC_READ | GENERIC_WRITE | DELETE, 0, NULL, CREATE_NEW, FILE_FLAG_DELETE_ON_CLOSE, NULL);
		if (g_file == INVALID_HANDLE_VALUE || GetFileType(g_file) != FILE_TYPE_DISK) { fprintf(stderr, "nao criou o arquivo: %lu\n", GetLastError()); return 3; }
		if (!DeviceIoControl(g_file, FSCTL_SET_SPARSE, NULL, 0, NULL, 0, &ret, NULL)) { fprintf(stderr, "sem arquivo esparso: %lu\n", GetLastError()); return 3; }
		size.QuadPart = (LONGLONG)(g_total * SS);
		if (!SetFilePointerEx(g_file, size, NULL, FILE_BEGIN) || !SetEndOfFile(g_file)) { fprintf(stderr, "sem tamanho: %lu\n", GetLastError()); return 3; }
	}

	/* MBR with one partition at <ocultos>: this is what makes f_mkfs write the real HiddSec. */
	memset(mbr, 0, SS);
	mbr[446 + 4] = 0x0C;
	put32(mbr + 446 + 8, g_hidden);
	put32(mbr + 446 + 12, (DWORD)sectors);
	mbr[510] = 0x55; mbr[511] = 0xAA;
	if (disk_write(0, mbr, 0, 1) != RES_OK) return 3;

	opt.fmt = FM_FAT32 | FM_SFD;
	opt.n_fat = 2;
	opt.align = cluster / SS;
	opt.n_root = 0;
	opt.au_size = cluster;
	r = f_mkfs("", &opt, work, sizeof work);
	if (r == FR_OK) r = f_mount(&fs, "", 0);
	if (r == FR_OK) r = f_setlabel(argv[6]);
	if (g_error) { fprintf(stderr, "erro de leitura ou escrita\n"); return 3; }
	if (r != FR_OK) {
		if (to_file) { fprintf(stderr, "FatFs recusou: %d\n", r); return 4; }
		printf("%I64u %I64u %lu RECUSADO %d\n", sectors, hidden, cluster, r);
		return 0;
	}

	if (disk_read(0, vbr, g_hidden, 1) != RES_OK || disk_read(0, info, g_hidden + 1, 1) != RES_OK) return 3;
	if (!to_file) {
		/* sectors hidden cluster reserved fat_sectors clusters (FSInfo keeps clusters - 1) */
		printf("%I64u %I64u %lu %u %lu %lu\n", sectors, hidden, cluster, vbr[14] | vbr[15] << 8, get32(vbr + 36), get32(info + 488) + 1);
		return 0;
	}
	printf("setores %I64u\nocultos %I64u\ncluster %lu\nrotulo %s\nserie %lu\n", sectors, hidden, cluster, argv[6], get32(vbr + 67));
	printf("ultimo-setor-gravado %lu\n", g_last - g_hidden);
	if (!dump()) return 3;
	CloseHandle(g_file);
	return 0;
}
