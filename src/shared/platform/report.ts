// The Reporter every app hands its model: it names this build and the system
// it runs on, and takes what nothing caught, a render error among them.
import { Reporter } from "@rabbit-ears/core/report";

export function appReporter(target: EventTarget = window): Reporter {
  const reporter = new Reporter(undefined, () => navigator.userAgent);
  reporter.version = __APP_VERSION__;
  target.addEventListener("error", (e) => {
    const { error, message } = e as ErrorEvent;
    reporter.report("uncaught", error ?? message);
  });
  target.addEventListener("unhandledrejection", (e) =>
    reporter.report("unhandled", (e as PromiseRejectionEvent).reason),
  );
  return reporter;
}
