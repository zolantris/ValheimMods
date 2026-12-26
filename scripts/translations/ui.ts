/**
 * Terminal color helpers and single-line TTY progress spinner.
 */

export const ANSI_RESET = "\x1b[0m";
export const ANSI_RED = "\x1b[31m";
export const ANSI_GREEN = "\x1b[32m";
export const ANSI_YELLOW = "\x1b[33m";
export const ANSI_CYAN = "\x1b[36m";
export const ANSI_MAGENTA = "\x1b[35m";
export const ANSI_DIM = "\x1b[2m";

export interface WritableTtyStream {
  isTTY?: boolean;
  write(chunk: string): boolean;
}

export function useColor(
  stream: WritableTtyStream | undefined = process.stdout,
  env: NodeJS.ProcessEnv = process.env,
): boolean {
  if (env.NO_COLOR) {
    return false;
  }
  if (env.FORCE_COLOR) {
    return true;
  }
  return Boolean(stream?.isTTY);
}

export function colorize(
  text: string,
  code: string,
  stream: WritableTtyStream | undefined = process.stdout,
  env: NodeJS.ProcessEnv = process.env,
): string {
  if (!useColor(stream, env)) {
    return text;
  }
  return `${code}${text}${ANSI_RESET}`;
}

/**
 * Single-line TTY progress loader that updates in place without spamming scrollback.
 */
export class BatchSpinner {
  static readonly FRAMES = ["|", "/", "-", "\\"] as const;

  readonly enabled: boolean;
  private readonly stream: WritableTtyStream;
  private message = "";
  private startedAt = 0;
  private frameIndex = 0;
  private timer: ReturnType<typeof setInterval> | null = null;

  constructor(enabled: boolean, stream: WritableTtyStream = process.stdout) {
    this.enabled = enabled;
    this.stream = stream;
  }

  get isRunning(): boolean {
    return this.timer !== null;
  }

  start(message: string): void {
    if (!this.enabled) {
      return;
    }
    this.message = message;
    this.startedAt = performance.now();
    this.frameIndex = 0;
    this.renderFrame();
    this.timer = setInterval(() => {
      this.renderFrame();
    }, 100);
    if (typeof this.timer.unref === "function") {
      this.timer.unref();
    }
  }

  update(message: string): void {
    this.message = message;
  }

  private renderFrame(): void {
    const elapsed = (performance.now() - this.startedAt) / 1000;
    const frame = colorize(
      BatchSpinner.FRAMES[this.frameIndex % BatchSpinner.FRAMES.length],
      ANSI_CYAN,
      this.stream,
    );
    const timer = colorize(`${elapsed.toFixed(1)}s`, ANSI_DIM, this.stream);
    this.stream.write(`\r\x1b[2K  ${frame} ${this.message} ${timer}`);
    this.frameIndex += 1;
  }

  stop(finalLine?: string | null): void {
    if (!this.enabled) {
      if (finalLine) {
        this.stream.write(`${finalLine}\n`);
      }
      return;
    }
    if (this.timer !== null) {
      clearInterval(this.timer);
      this.timer = null;
    }
    this.stream.write("\r\x1b[2K");
    if (finalLine) {
      this.stream.write(`${finalLine}\n`);
    }
  }
}
