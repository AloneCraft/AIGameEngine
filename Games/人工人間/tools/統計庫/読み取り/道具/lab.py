import os
import numpy as np,sys
D={'k75':'1 9 7 1 0 1 6 8 7 2 5 5 4 x 1 9 8 3 4 4 6 x 5 x 3 x x 2 0 6 2 x x 3 2 3 0 5 x 3 0 x x x T T x x T x x T 3 x x x x 2 x 2 x x x x',
'k70':'1 7 1 4 1 4 3 2 T 5 x 7 5 4 3 8 6 2 9 5 9 0 x 0 T 0 6 2 6 6 x x 2 9 8 9 8 x 8 0 6 x x 3 x 3 5 8 3 2 x 0 x x x x x x x x x x x x',
'k65':'7 1 6 1 x 1 x x 3 6 5 5 3 0 x 3 0 5 T 4 8 4 9 T 4 8 4 9 9 x 2 T 2 8 0 0 8 x 2 9 2 9 x 2 2 x 6 x x x 3 5 8 x 2 x 2 x x x x x x x'}
D['k60']='1 4 7 7 1 5 3 3 4 8 3 1 5 5 6 2 0 0 0 8 6 9 8 2 6 T 0 2 x 9 9 1 6 T T 2 1 x x x 2 x 9 2 9 4 x x x x x x 1 T x x x x x T 3 x x x'
D['k55']='4 1 T 1 0 1 x 3 7 7 1 5 x x 0 9 x 5 x 4 3 3 6 8 9 0 8 8 6 5 6 2 x 2 9 x 2 x x 8 2 6 x 2 2 x x 9 x 2 3 x x x x x x x 2 x x x x x'
K='0123456789Tx'
def 当てる(k,X):
    C=np.load(f'{os.path.dirname(os.path.abspath(__file__))}/{k}.npy'); L=np.array([K.index(c) for c in D[k].split()]); assert len(L)==64
    X=X.reshape(len(X),-1).astype(np.float32)/255; C=C.astype(np.float32)
    d=(X**2).sum(1)[:,None]+(C**2).sum(1)[None]-2*X@C.T
    return np.stack([d[:,L==i].min(1) for i in range(12)],1)
