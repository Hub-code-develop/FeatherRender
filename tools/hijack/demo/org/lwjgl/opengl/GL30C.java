// SPDX-License-Identifier: MIT
package org.lwjgl.opengl;

/** 演示用 LWJGL 替身（GL30C 子集），见 GL11C 的说明。 */
public final class GL30C
{
    private GL30C() { }

    public static native void glGenVertexArrays(int n, long arrays);

    public static native void glBindVertexArray(int array);
}
