// SPDX-License-Identifier: MIT
package featherrender.hijack;

import java.lang.instrument.Instrumentation;

/**
 * JVM 代理入口（<code>-javaagent:fr-hijack-agent.jar</code>）。
 * <p>
 * 挂上后在类加载期把 <code>org/lwjgl/opengl/GL*</code> 的调用重定向到 FeatherRender 的 JNI 桥；
 * 没被接管的调用（桥里没有同名同签名）保持原样。native 桥（libfrhijack）通过
 * <code>java.library.path</code> 查找，它再按环境变量 <code>FR_LIB</code> dlopen FeatherRender 的 libGL。
 * <p>
 * 代理参数可选：<code>verbose=false</code> 关闭逐类日志（默认打开）。
 */
public final class Agent
{
    private Agent() { }

    public static void premain(String agentArgs, Instrumentation inst)
    {
        boolean verbose = agentArgs == null || !agentArgs.contains("verbose=false");
        HijackTransformer transformer = new HijackTransformer(verbose);
        inst.addTransformer(transformer, false);
        if (verbose)
            System.err.println("[fr-hijack] 已挂载：运行时把 org.lwjgl.opengl.GL* 的调用重定向到 FeatherRender（不改源码、不改 jar、不需要真实 LWJGL）");
    }
}
