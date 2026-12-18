import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { StdioServerTransport } from "@modelcontextprotocol/sdk/server/stdio.js";
import { z } from "zod";
import { spawn } from "node:child_process";
import net from "node:net";
import { mkdtemp, writeFile, readFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { randomUUID } from "node:crypto";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PROMPT_SCRIPT = path.join(__dirname, "prompt.ps1");
// CLAUDY_PET_EXE points at another build (e.g. one built with `dotnet build -o`
// elsewhere), for testing while running pets hold a lock on bin/Release.
const PET_EXE =
    process.env.CLAUDY_PET_EXE ||
    path.join(__dirname, "PetOverlay", "bin", "Release", "net10.0-windows", "PetOverlay.exe");
const DEFAULT_TIMEOUT_SECONDS = 300;

// One pipe (and one Claudy) per MCP server process, so concurrent agent sessions
// each get their own pet instead of fighting over a single shared one. Generated
// once at process startup and reused for every ask_user call in this session.
const SESSION_ID = randomUUID();
const PIPE_NAME = `ClaudeAskUserPet-${SESSION_ID}`;
const PET_PIPE_PATH = `\\\\.\\pipe\\${PIPE_NAME}`;
const DISPLAY_NAME = path.basename(process.cwd()) || "Claudy";
const SESSION_CWD = process.cwd();

function connectPetPipe(timeoutMs) {
    return new Promise((resolve, reject) => {
        const socket = net.createConnection({ path: PET_PIPE_PATH });
        const timer = setTimeout(() => {
            socket.destroy();
            reject(new Error("pipe connect timeout"));
        }, timeoutMs);
        socket.once("connect", () => {
            clearTimeout(timer);
            resolve(socket);
        });
        socket.once("error", (err) => {
            clearTimeout(timer);
            reject(err);
        });
    });
}

// Opens the ONE connection actually used for the request/response, launching the
// pet and retrying if it isn't up yet. Deliberately avoids a separate "probe"
// connect-then-reconnect: the pipe server only allows one instance at a time
// (maxNumberOfServerInstances: 1), so a probe connection racing its own teardown
// against a second real connection can transiently fail with a busy pipe and
// silently punt to the PowerShell fallback.
// Resolves to { socket, launched } - launched says whether this call had to start
// the pet, which a summon reports back ("here now" vs "was already here").
// extraArgs only apply when it does launch (a summon starts it mid-screen).
async function connectToPetOrLaunch(extraArgs = []) {
    try {
        return { socket: await connectPetPipe(1500), launched: false };
    } catch {
        // not running yet - fall through and try to launch it
    }

    // spawn reports a missing/unlaunchable exe asynchronously via an 'error' event,
    // not by throwing - and an unhandled one would take the whole MCP server down.
    // Capture it instead so we can give up early and let the caller fall back.
    let spawnError = null;
    const child = spawn(
        PET_EXE,
        [
            "--pipe-name", PIPE_NAME,
            "--display-name", DISPLAY_NAME,
            "--parent-pid", String(process.pid),
            "--session-cwd", SESSION_CWD,
            ...extraArgs,
        ],
        { detached: true, stdio: "ignore", windowsHide: true }
    );
    child.on("error", (err) => {
        spawnError = err;
    });
    child.unref();

    for (let i = 0; i < 15; i++) {
        await new Promise((r) => setTimeout(r, 300));
        if (spawnError) throw new Error(`could not launch pet: ${spawnError.message}`);
        try {
            return { socket: await connectPetPipe(800), launched: true };
        } catch {
            // keep waiting for it to come up
        }
    }
    throw new Error("pet did not come up in time");
}

// One request line out, one response line back, over this session's own pipe.
// Resolves to { response, launched }. request may be a function of { launched },
// for a request that depends on whether this call had to start the pet.
function requestViaPet(request, responseTimeoutMs, launchArgs = []) {
    return new Promise(async (resolve, reject) => {
        let socket;
        let launched;
        try {
            ({ socket, launched } = await connectToPetOrLaunch(launchArgs));
        } catch (err) {
            return reject(err);
        }

        let buf = "";
        let settled = false;
        const safetyTimer = setTimeout(() => {
            if (settled) return;
            settled = true;
            socket.destroy();
            reject(new Error("pet did not respond in time"));
        }, responseTimeoutMs);

        socket.on("data", (chunk) => {
            if (settled) return;
            buf += chunk.toString("utf8");
            const nl = buf.indexOf("\n");
            if (nl === -1) return;
            settled = true;
            clearTimeout(safetyTimer);
            socket.end();
            try {
                resolve({ response: JSON.parse(buf.slice(0, nl)), launched });
            } catch (err) {
                reject(err);
            }
        });

        socket.on("error", (err) => {
            if (settled) return;
            settled = true;
            clearTimeout(safetyTimer);
            reject(err);
        });

        const payload = typeof request === "function" ? request({ launched }) : request;
        socket.write(JSON.stringify(payload) + "\n");
    });
}

async function runPromptViaPet(request, timeoutSeconds) {
    const { response } = await requestViaPet(request, (timeoutSeconds + 20) * 1000);
    return response;
}

function runPromptViaPowerShell(request, timeoutSeconds) {
    return new Promise(async (resolve, reject) => {
        const dir = await mkdtemp(path.join(tmpdir(), "ask-user-"));
        const requestPath = path.join(dir, "request.json");
        const responsePath = path.join(dir, "response.json");

        const cleanup = () => rm(dir, { recursive: true, force: true }).catch(() => {});

        try {
            await writeFile(requestPath, JSON.stringify(request), "utf8");
        } catch (err) {
            await cleanup();
            return reject(err);
        }

        const child = spawn(
            "powershell.exe",
            [
                "-NoProfile",
                "-NonInteractive",
                "-ExecutionPolicy", "Bypass",
                "-WindowStyle", "Hidden",
                "-File", PROMPT_SCRIPT,
                "-RequestPath", requestPath,
                "-ResponsePath", responsePath,
            ],
            { windowsHide: true }
        );

        let settled = false;
        const killTimer = setTimeout(() => {
            if (!settled) child.kill();
        }, (timeoutSeconds + 15) * 1000);

        child.on("error", async (err) => {
            if (settled) return;
            settled = true;
            clearTimeout(killTimer);
            await cleanup();
            reject(err);
        });

        child.on("exit", async () => {
            if (settled) return;
            settled = true;
            clearTimeout(killTimer);
            let result = { status: "cancelled", answer: null };
            try {
                const raw = await readFile(responsePath, "utf8");
                const bom = String.fromCharCode(0xfeff);
                result = JSON.parse(raw.startsWith(bom) ? raw.slice(bom.length) : raw);
            } catch {
                // no response file written (window closed abnormally, etc.)
            }
            await cleanup();
            resolve(result);
        });
    });
}

const server = new McpServer({ name: "ask-user", version: "0.1.0" });

// Who the prompt says is asking, from what the connecting client calls itself.
// The Codex CLI, its IDE extension and the ChatGPT desktop app share one MCP setup.
function askerName() {
    const client = server.server.getClientVersion();
    const name = client?.title || client?.name || "";
    if (/codex|chatgpt|openai/i.test(`${client?.name} ${client?.title}`)) return "Codex";
    if (!name || /claude/i.test(name)) return "Claude";
    return name;
}

server.registerTool(
    "ask_user",
    {
        title: "Ask User",
        description:
            "Show the user a small on-screen prompt (like a toast notification, bottom-right of their " +
            "primary screen) and wait for their response. Use this when you need a decision, a choice " +
            "among options, or free-text input from the user, especially when they may not be reading " +
            "the chat right now. Blocks until the user answers or the prompt times out.",
        inputSchema: {
            question: z.string().min(1).describe("The question or request to show the user."),
            kind: z
                .enum(["yesno", "choice", "text"])
                .default("yesno")
                .describe(
                    "'yesno' shows Yes/No buttons. 'choice' shows a button per entry in `options` " +
                        "(pick one). 'text' shows a text box for free-form input."
                ),
            options: z
                .array(z.string().min(1))
                .min(2)
                .optional()
                .describe("Required when kind is 'choice': the list of options to present, in order."),
            placeholder: z
                .string()
                .optional()
                .describe("Optional hint text shown above the input box when kind is 'text'."),
            timeoutSeconds: z
                .number()
                .int()
                .positive()
                .max(3600)
                .optional()
                .describe("Seconds to wait before the prompt auto-dismisses. Default 300 (5 minutes)."),
        },
        // Accurate, and they matter in Codex: without them it assumes the worst and
        // asks for approval in the terminal before the pet may ask you anything.
        annotations: { readOnlyHint: true, destructiveHint: false, openWorldHint: false },
    },
    async ({ question, kind, options, placeholder, timeoutSeconds }) => {
        const effectiveKind = kind ?? "yesno";
        const effectiveTimeout = timeoutSeconds ?? DEFAULT_TIMEOUT_SECONDS;

        if (effectiveKind === "choice" && (!options || options.length < 2)) {
            return {
                isError: true,
                content: [
                    { type: "text", text: "kind is 'choice' but `options` was missing or had fewer than 2 entries." },
                ],
            };
        }

        const payload = {
            asker: askerName(),
            question,
            kind: effectiveKind,
            options,
            placeholder,
            timeoutSeconds: effectiveTimeout,
        };

        let result;
        try {
            result = await runPromptViaPet(payload, effectiveTimeout);
        } catch (petErr) {
            console.error(`[ask-user] pet unreachable, falling back to plain popup: ${petErr.message}`);
            try {
                result = await runPromptViaPowerShell(payload, effectiveTimeout);
            } catch (err) {
                return {
                    isError: true,
                    content: [{ type: "text", text: `Failed to show prompt: ${err.message}` }],
                };
            }
        }

        if (result.status === "answered") {
            return { content: [{ type: "text", text: `User answered: ${result.answer}` }] };
        }
        if (result.status === "timeout") {
            return {
                content: [
                    { type: "text", text: `No response — the prompt timed out after ${effectiveTimeout}s.` },
                ],
            };
        }
        return { content: [{ type: "text", text: "User dismissed the prompt without answering." }] };
    }
);

// Manual summon. Goes over this session's own pipe like ask_user does, so the pet
// that shows up is the very one this session's questions will go to - and since
// it connects before it ever launches, a second summon finds the pet already
// running instead of starting another (the pet's per-pipe mutex backs that up).
async function summonPet() {
    // The question/timeout only matter to a pet built before summon existed: it
    // would read this as an ask_user prompt, so make that a short, readable one
    // rather than a blank card left up for five minutes.
    const request = ({ launched }) => ({
        type: "summon",
        fresh: launched,
        question: "I'm here! (This pet is an older build - rebuild PetOverlay for the real summon.)",
        kind: "yesno",
        timeoutSeconds: 8,
    });
    let reply;
    try {
        reply = await requestViaPet(request, 15000, ["--summoned", "1"]);
    } catch (err) {
        return { isError: true, content: [{ type: "text", text: `Couldn't summon Claudy: ${err.message}` }] };
    }

    const { response, launched } = reply;
    const name = response.answer || DISPLAY_NAME;
    switch (response.status) {
        case "summoned":
            return { content: [{ type: "text", text: `Claudy ("${name}") is on screen now, in the middle.` }] };
        case "already_here":
            return {
                content: [
                    {
                        type: "text",
                        text: `This session's Claudy ("${name}") was already running, so no second one was started - it's walking to the middle of the screen to say hi.`,
                    },
                ],
            };
        case "fenced":
            return {
                content: [
                    {
                        type: "text",
                        text: `This session's Claudy ("${name}") was already running and is fenced in, so it stayed in its pen and called out from there.`,
                    },
                ],
            };
        default:
            return {
                content: [
                    {
                        type: "text",
                        text:
                            `Claudy answered "${response.status}"${launched ? " right after launching" : ""} instead of a summon ` +
                            "reply - it's probably an older PetOverlay build. Close it and rebuild PetOverlay.",
                    },
                ],
            };
    }
}

server.registerTool(
    "summon",
    {
        title: "Summon Claudy",
        description:
            "Bring this session's Claudy desktop pet on screen (the same pet ask_user prompts appear on). " +
            "Launches it in the middle of the screen if it isn't running; if it already is, no second pet is " +
            "started - it walks to the middle and says it's already here (or stays put if the user fenced it in). " +
            "Only call this when the user asks for Claudy.",
        inputSchema: {},
        annotations: { readOnlyHint: false, destructiveHint: false, idempotentHint: true, openWorldHint: false },
    },
    async () => summonPet()
);

// Shows up in Claude Code as a slash command (/mcp__ask-user__summon).
server.registerPrompt(
    "summon",
    {
        title: "Summon Claudy",
        description: "Bring this session's Claudy pet on screen",
    },
    () => ({
        messages: [
            {
                role: "user",
                content: {
                    type: "text",
                    text:
                        "Call the ask-user `summon` tool now to bring this session's Claudy on screen. " +
                        "Then reply with one short line saying what it reported. Do nothing else.",
                },
            },
        ],
    })
);

const transport = new StdioServerTransport();
await server.connect(transport);
