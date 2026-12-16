// SPDX-License-Identifier: MIT
package org.lwjgl.opengl;

/**
 * 演示用的 LWJGL 替身：只有 native 方法声明，没有任何实现，也不会加载真正的 lwjgl 原生库。
 * 这 5 个文件对应真实游戏里 LWJGL 3 的 GL11C / GL15C / GL20C / GL30C；
 * 方法签名与本仓库 JNI 桥（C ABI 风格：GLboolean→byte、指针/尺寸→long）一一对应。
 * 挂上 fr-hijack-agent 之后，编译器在类加载期把这些方法的调用改道到 featherrender.hijack.GLBridge，
 * 于是这些替身类根本不会被加载。
 */
public final class GL11C
{
    private GL11C() { }

    public static native void glViewport(int x, int y, int width, int height);

    public static native void glClearColor(float r, float g, float b, float a);

    public static native void glClear(int mask);

    public static native void glEnable(int cap);

    public static native void glDrawArrays(int mode, int first, int count);

    public static native void glFinish();

    public static native int glGetError();

    public static native void glGetIntegerv(int pname, long data);

    public static native void glReadPixels(int x, int y, int width, int height, int format, int type, long pixels);
}
