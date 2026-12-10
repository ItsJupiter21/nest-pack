# Third-party code in nest-pack's sparrow engine

`src/sparrow/wasm.js` is engine-sparrow/ (MIT, as nest-pack) compiled to WebAssembly together with the crates
below. Notably: sparrow (MIT, Jeroen Gardeyn, https://github.com/JeroenGar/sparrow, `sparrow-LICENSE.txt`) and
jagua-rs (MPL-2.0, Jeroen Gardeyn: its source, unchanged, is at https://crates.io/crates/jagua-rs/2.0.0 and
https://github.com/JeroenGar/jagua-rs). SVGnest's notice is in `SVGnest-LICENSE.txt`.

| crate | version | licence | source |
|---|---|---|---|
| anyhow | 1.0.105 | MIT OR Apache-2.0 | https://github.com/dtolnay/anyhow |
| approx | 0.5.1 | Apache-2.0 | https://github.com/brendanzab/approx |
| bumpalo | 3.20.4 | MIT OR Apache-2.0 | https://github.com/fitzgen/bumpalo |
| byteorder | 1.5.1 | Unlicense OR MIT | https://github.com/BurntSushi/byteorder |
| cfg-if | 1.0.5 | MIT OR Apache-2.0 | https://github.com/rust-lang/cfg-if |
| chacha20 | 0.10.2 | MIT OR Apache-2.0 | https://github.com/RustCrypto/stream-ciphers |
| crossbeam-deque | 0.8.8 | MIT OR Apache-2.0 | https://github.com/crossbeam-rs/crossbeam |
| crossbeam-epoch | 0.9.21 | MIT OR Apache-2.0 | https://github.com/crossbeam-rs/crossbeam |
| crossbeam-utils | 0.8.23 | MIT OR Apache-2.0 | https://github.com/crossbeam-rs/crossbeam |
| document-features | 0.2.12 | MIT OR Apache-2.0 | https://github.com/slint-ui/document-features |
| dtoa | 1.0.11 | MIT OR Apache-2.0 | https://github.com/dtolnay/dtoa |
| either | 1.19.0 | MIT OR Apache-2.0 | https://github.com/rayon-rs/either |
| float-cmp | 0.10.0 | MIT | https://github.com/mikedilger/float-cmp |
| float_next_after | 2.0.0 | MIT | https://gitlab.com/bronsonbdevost/next_afterf |
| futures-core | 0.3.34 | MIT OR Apache-2.0 | https://github.com/rust-lang/futures-rs |
| futures-task | 0.3.34 | MIT OR Apache-2.0 | https://github.com/rust-lang/futures-rs |
| futures-util | 0.3.34 | MIT OR Apache-2.0 | https://github.com/rust-lang/futures-rs |
| geo | 0.33.1 | MIT OR Apache-2.0 | https://github.com/georust/geo |
| geo-types | 0.7.21 | MIT OR Apache-2.0 | https://github.com/georust/geo |
| geographiclib-rs | 0.2.7 | MIT | https://github.com/georust/geographiclib-rs |
| getrandom | 0.4.4 | MIT OR Apache-2.0 | https://github.com/rust-random/getrandom |
| hash32 | 0.3.1 | MIT OR Apache-2.0 | https://github.com/japaric/hash32 |
| heapless | 0.8.0 | MIT OR Apache-2.0 | https://github.com/rust-embedded/heapless |
| i_float | 1.16.0 | MIT | https://github.com/iShape-Rust/iFloat |
| i_key_sort | 0.10.3 | MIT | https://github.com/iShape-Rust/iKeySort |
| i_overlay | 4.5.2 | MIT OR Apache-2.0 | https://github.com/iShape-Rust/iOverlay |
| i_shape | 1.18.0 | MIT | https://github.com/iShape-Rust/iShape |
| i_tree | 0.18.0 | MIT | https://github.com/iShape-Rust/iTree |
| itertools | 0.15.0 | MIT OR Apache-2.0 | https://github.com/rust-itertools/itertools |
| itoa | 1.0.19 | MIT OR Apache-2.0 | https://github.com/dtolnay/itoa |
| jagua-rs | 2.0.0 | MPL-2.0 | https://github.com/JeroenGar/jagua-rs |
| js-sys | 0.3.107 | MIT OR Apache-2.0 | https://github.com/wasm-bindgen/wasm-bindgen/tree/master/crates/js-sys |
| libm | 0.2.16 | MIT | https://github.com/rust-lang/compiler-builtins |
| litrs | 1.1.0 | MIT OR Apache-2.0 | https://github.com/LukasKalbertodt/litrs |
| log | 0.4.35 | MIT OR Apache-2.0 | https://github.com/rust-lang/log |
| memchr | 2.8.4 | Unlicense OR MIT | https://github.com/BurntSushi/memchr |
| num-traits | 0.2.19 | MIT OR Apache-2.0 | https://github.com/rust-num/num-traits |
| numfmt | 1.2.0 | MIT | https://github.com/kurtlawrence/numfmt |
| ordered-float | 5.5.1 | MIT | https://github.com/reem/rust-ordered-float |
| pin-project-lite | 0.2.19 | Apache-2.0 OR MIT | https://github.com/taiki-e/pin-project-lite |
| proc-macro2 | 1.0.107 | MIT OR Apache-2.0 | https://github.com/dtolnay/proc-macro2 |
| quote | 1.0.47 | MIT OR Apache-2.0 | https://github.com/dtolnay/quote |
| rand | 0.10.5 | MIT OR Apache-2.0 | https://github.com/rust-random/rand |
| rand_core | 0.10.1 | MIT OR Apache-2.0 | https://github.com/rust-random/rand_core |
| rand_distr | 0.6.0 | MIT OR Apache-2.0 | https://github.com/rust-random/rand_distr |
| rand_pcg | 0.10.3 | MIT OR Apache-2.0 | https://github.com/rust-random/rngs |
| rayon | 1.12.0 | MIT OR Apache-2.0 | https://github.com/rayon-rs/rayon |
| rayon-core | 1.13.0 | MIT OR Apache-2.0 | https://github.com/rayon-rs/rayon |
| robust | 1.2.0 | MIT OR Apache-2.0 | https://github.com/georust/robust |
| rstar | 0.12.2 | MIT OR Apache-2.0 | https://github.com/georust/rstar |
| serde | 1.0.230 | MIT OR Apache-2.0 | https://github.com/serde-rs/serde |
| serde_core | 1.0.230 | MIT OR Apache-2.0 | https://github.com/serde-rs/serde |
| serde_derive | 1.0.230 | MIT OR Apache-2.0 | https://github.com/serde-rs/serde |
| serde_json | 1.0.157 | MIT OR Apache-2.0 | https://github.com/serde-rs/json |
| sif-itree | 0.4.1 | MIT OR Apache-2.0 | https://codeberg.org/adamreichold/sif-itree |
| slab | 0.4.12 | MIT | https://github.com/tokio-rs/slab |
| slotmap | 1.1.1 | Zlib | https://github.com/orlp/slotmap |
| smallvec | 1.16.6 | MIT OR Apache-2.0 | https://github.com/smallvec/smallvec |
| sparrow | 0.3.0 | MIT | https://github.com/JeroenGar/sparrow |
| stable_deref_trait | 1.2.1 | MIT OR Apache-2.0 | https://github.com/storyyeller/stable_deref_trait |
| svg | 0.18.0 | Apache-2.0 OR MIT | https://github.com/bodoni/svg |
| syn | 3.0.10 | MIT OR Apache-2.0 | https://github.com/dtolnay/syn |
| tap | 1.0.1 | MIT | https://github.com/myrrlyn/tap |
| thiserror | 2.0.21 | MIT OR Apache-2.0 | https://github.com/dtolnay/thiserror |
| thiserror-impl | 2.0.21 | MIT OR Apache-2.0 | https://github.com/dtolnay/thiserror |
| unicode-ident | 1.0.27 | (MIT OR Apache-2.0) AND Unicode-3.0 | https://github.com/dtolnay/unicode-ident |
| wasm-bindgen | 0.2.130 | MIT OR Apache-2.0 | https://github.com/wasm-bindgen/wasm-bindgen |
| wasm-bindgen-macro | 0.2.130 | MIT OR Apache-2.0 | https://github.com/wasm-bindgen/wasm-bindgen/tree/master/crates/macro |
| wasm-bindgen-macro-support | 0.2.130 | MIT OR Apache-2.0 | https://github.com/wasm-bindgen/wasm-bindgen/tree/main/crates/macro-support |
| wasm-bindgen-shared | 0.2.130 | MIT OR Apache-2.0 | https://github.com/wasm-bindgen/wasm-bindgen/tree/master/crates/shared |
| web-time | 1.1.0 | MIT OR Apache-2.0 | https://github.com/daxpedda/web-time |
| zmij | 1.0.23 | MIT | https://github.com/dtolnay/zmij |
