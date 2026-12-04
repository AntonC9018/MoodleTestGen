# JavaScript Bundle Provenance

This document records the build inputs, bundler version, and resolved npm dependency
tree embedded inside `MoodleTestGen.Print` (`MoodleTestGen.Print.docx-conversion.cjs`).

## Build Configuration

- **Package:** `moodletestgen-print-docx`
- **Bundler:** `esbuild@0.28.2`
- **Entry point:** `js/index.js`
- **Output artifact:** `js/dist/docx-conversion.cjs`
- **Embedded resource LogicalName:** `MoodleTestGen.Print.docx-conversion.cjs`
- **Output size (bytes):** `451661`
- **Output SHA-256:** `c06736247315cae1ed27be76b30156b1aa00dfe9a6196502b5a772fc7bc0babb`
- **Combined NuGet license expression:** `MIT AND ISC AND Zlib`

Build command (executed inside `src/MoodleTestGen.Print/js/`):

```sh
esbuild index.js --bundle --platform=node --format=cjs --target=node20 --minify --outfile=dist/docx-conversion.cjs
```

## Source Inputs

| File | Size (bytes) | SHA-256 |
| --- | ---: | --- |
| `js/index.js` | 3175 | `2af1348f836c1fa11701d918c76344294de2ec0b637ef68c5772c2f12c1891f4` |
| `js/normalize-ooxml.js` | 6022 | `f684a5b1a05a7f089722063b87152718a2e65ac6f52910a7401ae613d49ba471` |
| `js/package.json` | 613 | `0494baa65c385a7c84736c77f4774aa9f1adf75633c09066eb32be6583b5992d` |
| `js/package-lock.json` | 20950 | `d87be8a7e4d6152f87f5f43006fd714f02e1a8452144d43f807a0e9281824e47` |
| `js/scripts/notices.mjs` | 12008 | `063fccec178709e9ecc4b6ea3de881db52836754c9a1af98d1420b7a7d476814` |

## License Elections

- `jszip` (`MIT OR GPL-3.0-or-later`): **MIT** elected.
- `pizzip` (`MIT OR GPL-3.0`): **MIT** elected.
- `pako` (`MIT AND Zlib`): both MIT and Zlib notices retained.

## Bundled Third-Party Packages

| Package | Version | Declared License | Elected License | Integrity |
| --- | --- | --- | --- | --- |
| `@xmldom/xmldom` | `0.9.12` | `MIT` | `MIT` | `sha512-5AXjrcMClTryPe9LgZrygpB1lj7s0S9E0+W+AHaVKAVyHanafK86iPSvG5xHVSp/jC+VH1UXu0TAEmY279xH7A==` |
| `core-util-is` | `1.0.3` | `MIT` | `MIT` | `sha512-ZQBvi1DcpJ4GDqanjucZ2Hj3wEO5pZDS89BWbkcrvdxksJorwUDDZamX9ldFkp9aw2lmBDLgkObEA4DWNJ9FYQ==` |
| `docx-templates` | `4.15.1` | `MIT` | `MIT` | `sha512-TNBy44Be+cYwd++67s7dzQ28LGVA9EOxF8HaZfgMknLzLjIlG4df8/cwxRwgeZJzP0XbhgNauVU5IL35LdfQ+Q==` |
| `immediate` | `3.0.6` | `MIT` | `MIT` | `sha512-XXOFtyqDjNDAQxVfYxuF7g9Il/IbWmmlQg2MYKOH8ExIT1qg6xc4zyS3HaEEATgs1btfzxq15ciUiY7gjSXRGQ==` |
| `inherits` | `2.0.4` | `ISC` | `ISC` | `sha512-k/vGaX4/Yla3WzyMCvTQOXYeIHvqOKtnqBduzTHpzpQZzAskKMhZ2K+EnBiSM9zGSoIFeMpXKxa4dYeZIQqewQ==` |
| `isarray` | `1.0.0` | `MIT` | `MIT` | `sha512-VLghIWNM6ELQzo7zwmcg0NmTVyWKYjvIeM83yjp0wRDTmUnrM678fQbcKBo6n2CJEF0szoG//ytg+TKla89ALQ==` |
| `jszip` | `3.10.2` | `(MIT OR GPL-3.0-or-later)` | `MIT` | `sha512-3l+rb15IOWtUhU0H5MFqES/T6Kh7abYwjosBey/vD6hDt8zoEffkSC5Ws5SGtgVw3gBx2NEbhTeSW1+kWkpyTQ==` |
| `lie` | `3.3.0` | `MIT` | `MIT` | `sha512-UaiMJzeWRlEujzAuw5LokY1L5ecNQYZKfmyZ9L7wDHb/p5etKaxXhohBcrw0EYby+G/NA52vRSN4N39dxHAIwQ==` |
| `pako` | `1.0.11` | `(MIT AND Zlib)` | `(MIT AND Zlib)` | `sha512-4hLB8Py4zZce5s4yd9XzopqwVv/yGNhV1Bl8NTmCq1763HeK2+EwVTv+leGeL13Dnh2wfbqowVPXCIO0z4taYw==` |
| `pako` | `2.2.0` | `(MIT AND Zlib)` | `(MIT AND Zlib)` | `sha512-zJq6RP/5q+TO2OpFV3FHzlPnFjmkb7Nc99a5SNjJE+uu/PkpChs+NIZSSzbBoD+6kjiISXjfYdwj1ZRQ81dz/w==` |
| `pizzip` | `3.3.0` | `(MIT OR GPL-3.0)` | `MIT` | `sha512-seR2ALUYS4Z0GCs0sVwXWImhBsoCImXpHr+ExNfIZ9G0czvHqpUxlJgwHCl1BBHFyU3nUFmZJPFEEWbpY8cKRg==` |
| `process-nextick-args` | `2.0.1` | `MIT` | `MIT` | `sha512-3ouUOpQhtgrbOa17J7+uxOTpITYWaGP7/AhoR3+A+/1e9skrzelGi/dXzEYyvbxubEF6Wn2ypscTKiKJFFn1ag==` |
| `readable-stream` | `2.3.8` | `MIT` | `MIT` | `sha512-8p0AUk4XODgIewSi0l8Epjs+EVnWiK7NoDIEGU0HhE7+ZyY8D1IMY7odu5lRrFXGg71L15KG8QrPmum45RTtdA==` |
| `safe-buffer` | `5.1.2` | `MIT` | `MIT` | `sha512-Gd2UZBJDkXlY7GbJxfsE8/nvKkUEU1G38c1siN6QP6a9PT9MmHB8GnpscSmMJSoF8LOIrt8ud/wPtojys4G6+g==` |
| `sax` | `1.3.0` | `ISC` | `ISC` | `sha512-0s+oAmw9zLl1V1cS9BtZN7JAd0cW5e0QH4W3LWEK6a4LaLEA2OTpGYWDY+6XasBLtz6wkm3u1xRw95mRuJ59WA==` |
| `setimmediate` | `1.0.5` | `MIT` | `MIT` | `sha512-MATJdZp8sLqDl/68LfQmbP8zKPLQNV6BIZoIgrscFDQ+RsvK/BxeDQOgyxKKoh0y/8h3BqVFnCqQ/gd+reiIXA==` |
| `string_decoder` | `1.1.1` | `MIT` | `MIT` | `sha512-n/ShnvDi6FHbbVfviro+WojiFzv+s8MPMHBczVePfUpDJLwoLT0ht1l4YwBCbi8pJAveEEdnkHyPyTP/mzRfwg==` |
| `util-deprecate` | `1.0.2` | `MIT` | `MIT` | `sha512-EPD5q1uXyFxJpCrLnCc1nHnq3gOa6DZBocAIiI2TaSCA7VCJ1UJDMagCzIkXNsUYfD1daK//LTEQ8xiIbrHtcw==` |

## Regeneration

Run inside `src/MoodleTestGen.Print/js/`:

```sh
npm ci && npm run bundle
```
