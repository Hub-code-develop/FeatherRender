// SPDX-License-Identifier: MIT
package org.lwjgl.opengl;

/** 演示用 LWJGL 替身（GL15C 子集），见 GL11C 的说明。 */
public final class GL15C
{
    private GL15C() { }

    public static native void glGenBuffers(int n, long buffers);

    public static native void glBindBuffer(int target, int buffer);

    public static native void glBufferData(int target, long size, long data, int usage);
}
