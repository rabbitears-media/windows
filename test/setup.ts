import { cleanup } from "@testing-library/react";
import { afterEach } from "vitest";

// jsdom does not implement load() and logs each call.
HTMLMediaElement.prototype.load = () => {};

afterEach(cleanup);
