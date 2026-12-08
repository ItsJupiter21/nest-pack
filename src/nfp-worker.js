// A helper worker: works out no-fit polygons for the packing worker, over the MessagePort the page hands it.
import { outerNfp } from "./shapes.js";

self.onmessage = (event) => {
  const port = event.data.port;
  port.onmessage = (e) => {
    const { job, A, B } = e.data;
    port.postMessage({ job, nfp: outerNfp(A, B) });
  };
};
