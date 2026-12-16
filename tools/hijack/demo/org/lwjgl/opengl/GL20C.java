// SPDX-License-Identifier: MIT
package org.lwjgl.opengl;

/** 演示用 LWJGL 替身（GL20C 子集），见 GL11C 的说明。 */
public final class GL20C
{
    private GL20C() { }

    public static native int glCreateShader(int type);

    public static native void glShaderSource(int shader, int count, long strings, long length);

    public static native void glCompileShader(int shader);

    public static native void glGetShaderiv(int shader, int pname, long params);

    public static native int glCreateProgram();

    public static native void glAttachShader(int program, int shader);

    public static native void glLinkProgram(int program);

    public static native void glGetProgramiv(int program, int pname, long params);

    public static native void glUseProgram(int program);

    public static native int glGetUniformLocation(int program, long name);

    public static native void glUniform4f(int location, float v0, float v1, float v2, float v3);

    public static native void glEnableVertexAttribArray(int index);

    public static native void glVertexAttribPointer(int index, int size, int type, byte normalized, int stride, long pointer);
}
